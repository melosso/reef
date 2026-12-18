// Source/Reef/Core/Services/NotificationService.cs
// Service for sending system notifications via email destinations

using Dapper;
using Microsoft.Data.Sqlite;
using Reef.Core.Destinations;
using Reef.Core.PublicIds;
using Reef.Core.Models;
using Reef.Core.Notifications;
using Reef.Core.TemplateEngines;
using Scriban;
using Scriban.Runtime;
using Serilog;
using System.Text.Json;
using Reef.Legacy.Models;

namespace Reef.Core.Services;

/// <summary>
/// Service for sending system notifications via configured email destinations
/// All notifications are routed through EmailDestination for maximum flexibility
/// Notification settings are database-persisted with encryption
/// </summary>
public class NotificationService
{
    private readonly string _connectionString;
    private readonly HttpClient _httpClient;
    private readonly EncryptionService _encryptionService;
    private readonly NotificationThrottler _throttler;
    private readonly NotificationTemplateService _templateService;
    private readonly ScribanTemplateEngine _scribanEngine;
    private readonly PublicIdMap _ids;

    // Debouncing state for email approval notifications to prevent spam when multiple approvals are created rapidly
    private static readonly SemaphoreSlim _approvalNotificationLock = new SemaphoreSlim(1, 1);
    private static CancellationTokenSource? _approvalNotificationCts;
    private static readonly TimeSpan _approvalNotificationDebounceDelay = TimeSpan.FromSeconds(10);

    public NotificationService(
        string connectionString,
        EncryptionService encryptionService,
        NotificationThrottler throttler,
        NotificationTemplateService templateService,
        ScribanTemplateEngine scribanEngine,
        PublicIdMap ids)
    {
        _ids = ids;
        _connectionString = connectionString;
        _encryptionService = encryptionService;
        _throttler = throttler;
        _templateService = templateService;
        _scribanEngine = scribanEngine;
        _httpClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(30)
        };
    }

    /// <summary>
    /// Get current notification settings from database
    /// </summary>
    private async Task<NotificationSettings?> GetNotificationSettingsAsync(CancellationToken ct = default)
    {
        try
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync(ct);

            const string sql = "SELECT * FROM NotificationSettings LIMIT 1";
            var result = await connection.QueryFirstOrDefaultAsync<NotificationSettings>(new CommandDefinition(sql, cancellationToken: ct));
            return result;
        }
        catch (Exception ex)
        {
            Log.Error("Error retrieving notification settings from database: {Error}", ex.Message);
            return null;
        }
    }

    /// <summary>
    /// Get destination by ID, with encrypted config
    /// </summary>
    private async Task<Destination?> GetDestinationAsync(int destinationId, CancellationToken ct = default)
    {
        try
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync(ct);

            const string sql = "SELECT * FROM Destinations WHERE Id = @Id AND IsActive = 1";
            var result = await connection.QueryFirstOrDefaultAsync<Destination>(
                new CommandDefinition(sql, new { Id = destinationId }, cancellationToken: ct));
            return result;
        }
        catch (Exception ex)
        {
            Log.Error("Error retrieving destination {DestinationId}: {Error}", destinationId, ex.Message);
            return null;
        }
    }

    /// <summary>
    /// Update the email approval cooldown timestamp in the database after sending notification
    /// This persists the cooldown across application restarts
    /// </summary>
    private async Task UpdateEmailApprovalCooldownTimestampAsync(int settingsId, CancellationToken ct = default)
    {
        try
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync(ct);

            const string sql = @"
                UPDATE NotificationSettings
                SET NewEmailApprovalCooldownTimestamp = @Timestamp, UpdatedAt = @UpdatedAt
                WHERE Id = @Id";

            await connection.ExecuteAsync(new CommandDefinition(sql, new
            {
                Id = settingsId,
                Timestamp = DateTime.UtcNow.ToString("o"),
                UpdatedAt = DateTime.UtcNow.ToString("o")
            }, cancellationToken: ct));

            Log.Debug("Updated email approval cooldown timestamp for settings {SettingsId}", settingsId);
        }
        catch (Exception ex)
        {
            Log.Error("Error updating email approval cooldown timestamp: {Error}", ex.Message);
        }
    }

    // Workflow runs reuse profile templates
    public Task SendWorkflowRunAsync(Reef.Core.Workflows.Models.WorkflowExecution run, string workflowName, CancellationToken ct = default)
    {
        var execution = new ProfileExecution
        {
            Id = run.Id, ProfileId = run.WorkflowId, ProfileName = workflowName, StartedAt = run.StartedAt, CompletedAt = run.CompletedAt, Status = run.Status,
            ErrorMessage = run.ErrorMessage, RowCount = run.Nodes.Count == 0 ? 0 : run.Nodes.Max(n => n.RowCount), TriggeredBy = run.TriggerNodeId,
            ExecutionTimeMs = run.CompletedAt is { } done ? (long)(done - run.StartedAt).TotalMilliseconds : null
        };
        var workflow = new Profile { Id = run.WorkflowId, Name = workflowName, Code = "", Query = "", Hash = "" };
        return run.Status == Reef.Core.Workflows.Models.WorkflowRunStatus.Failed
            ? SendExecutionFailureAsync(execution, workflow, ct)
            : SendExecutionSuccessAsync(execution, workflow, ct);
    }

    /// <summary>
    /// Send notification for successful profile execution
    /// Uses throttling to prevent excessive emails (max once per 30 minutes per profile)
    /// </summary>
    public async Task SendExecutionSuccessAsync(ProfileExecution execution, Profile profile, CancellationToken ct = default)
    {
        try
        {
            var settings = await GetNotificationSettingsAsync(ct);
            if (settings == null || !settings.IsEnabled || !settings.NotifyOnProfileSuccess)
            {
                return;
            }

            // Check throttling - max once per 30 minutes per profile
            if (!_throttler.ShouldNotifyProfileSuccess(profile.Id))
            {
                Log.Debug("Profile success notification throttled for profile {ProfileCode} ({ProfileName})", profile.Code, profile.Name);
                return;
            }

            var (subject, body, ctaButtonText, ctaUrlOverride) = await LoadTemplateAsync("ProfileSuccess");

            // Build context with per-template CTA settings
            var context = BuildSuccessEmailContext(execution, profile, settings, ctaButtonText, ctaUrlOverride);

            // Render subject and body
            var renderedSubject = await RenderEmailTemplateAsync(subject, context);
            var renderedBody = await RenderEmailTemplateAsync(body, context);

            await SendSystemNotificationAsync(renderedSubject, renderedBody, settings, ct);
            Log.Information("Sent success notification for execution {ExecutionId} (profile {ProfileCode} {ProfileName})",
                execution.Id, profile.Code, profile.Name);
        }
        catch (Exception ex)
        {
            Log.Error("Error sending success notification for execution {ExecutionId}: {Error}", execution.Id, ex.Message);
        }
    }

    /// <summary>
    /// Send notification for failed profile execution
    /// Uses throttling to prevent excessive emails (max once per 5 minutes per profile)
    /// </summary>
    public async Task SendExecutionFailureAsync(ProfileExecution execution, Profile profile, CancellationToken ct = default)
    {
        try
        {
            var settings = await GetNotificationSettingsAsync(ct);
            if (settings == null || !settings.IsEnabled || !settings.NotifyOnProfileFailure)
            {
                return;
            }

            // Check throttling - max once per 5 minutes per profile (failures are more important)
            if (!_throttler.ShouldNotifyProfileFailure(profile.Id))
            {
                Log.Debug("Profile failure notification throttled for profile {ProfileCode} ({ProfileName})", profile.Code, profile.Name);
                return;
            }

            var (subject, body, ctaButtonText, ctaUrlOverride) = await LoadTemplateAsync("ProfileFailure");

            // Build context with per-template CTA settings
            var context = BuildFailureEmailContext(execution, profile, settings, ctaButtonText, ctaUrlOverride);

            // Render subject and body
            var renderedSubject = await RenderEmailTemplateAsync(subject, context);
            var renderedBody = await RenderEmailTemplateAsync(body, context);

            await SendSystemNotificationAsync(renderedSubject, renderedBody, settings, ct);
            Log.Information("Sent failure notification for execution {ExecutionId} (profile {ProfileCode} {ProfileName})",
                execution.Id, profile.Code, profile.Name);
        }
        catch (Exception ex)
        {
            Log.Error("Error sending failure notification for execution {ExecutionId}: {Error}", execution.Id, ex.Message);
        }
    }



    /// <summary>
    /// Send notification for job success
    /// Uses throttling to prevent excessive emails (max once per 30 minutes per job)
    /// </summary>
    public async Task SendJobSuccessAsync(int jobId, string jobName, Dictionary<string, object> jobDetails, CancellationToken ct = default)
    {
        try
        {
            var settings = await GetNotificationSettingsAsync(ct);
            if (settings == null || !settings.IsEnabled || !settings.NotifyOnJobSuccess)
            {
                return;
            }

            // Check throttling - max once per 30 minutes per job
            if (!_throttler.ShouldNotifyJobSuccess(jobId))
            {
                Log.Debug("Job success notification throttled for job {JobId}", jobId);
                return;
            }

            var (subject, body, ctaButtonText, ctaUrlOverride) = await LoadTemplateAsync("JobSuccess");

            // Build context with per-template CTA settings
            var context = BuildJobSuccessContext(jobId, jobName, jobDetails, settings, ctaButtonText, ctaUrlOverride);

            // Render subject and body
            var renderedSubject = await RenderEmailTemplateAsync(subject, context);
            var renderedBody = await RenderEmailTemplateAsync(body, context);

            await SendSystemNotificationAsync(renderedSubject, renderedBody, settings, ct);
            Log.Information("Sent job success notification for job {JobId} ({JobName})", jobId, jobName);
        }
        catch (Exception ex)
        {
            Log.Error("Error sending job success notification for {JobName}: {Error}", jobName, ex.Message);
        }
    }

    /// <summary>
    /// Send notification for job failure
    /// Uses throttling to prevent excessive emails (max once per 5 minutes per job)
    /// </summary>
    public async Task SendJobFailureAsync(int jobId, string jobName, string errorMessage, CancellationToken ct = default)
    {
        try
        {
            var settings = await GetNotificationSettingsAsync(ct);
            if (settings == null || !settings.IsEnabled || !settings.NotifyOnJobFailure)
            {
                return;
            }

            // Check throttling - max once per 5 minutes per job (failures are more important)
            if (!_throttler.ShouldNotifyJobFailure(jobId))
            {
                Log.Debug("Job failure notification throttled for job {JobId}", jobId);
                return;
            }

            var (subject, body, ctaButtonText, ctaUrlOverride) = await LoadTemplateAsync("JobFailure");

            // Build context with per-template CTA settings
            var context = BuildJobFailureContext(jobId, jobName, errorMessage ?? "Unknown error", settings, ctaButtonText, ctaUrlOverride);

            // Render subject and body
            var renderedSubject = await RenderEmailTemplateAsync(subject, context);
            var renderedBody = await RenderEmailTemplateAsync(body, context);

            await SendSystemNotificationAsync(renderedSubject, renderedBody, settings, ct);
            Log.Information("Sent job failure notification for job {JobId} ({JobName})", jobId, jobName);
        }
        catch (Exception ex)
        {
            Log.Error("Error sending job failure notification for {JobName}: {Error}", jobName, ex.Message);
        }
    }

    /// <summary>
    /// Send notification for new user creation
    /// </summary>
    public async Task SendNewUserNotificationAsync(string username, string email, CancellationToken ct = default)
    {
        try
        {
            var settings = await GetNotificationSettingsAsync(ct);
            if (settings == null || !settings.IsEnabled || !settings.NotifyOnNewUser)
            {
                return;
            }

            var (subject, body, ctaButtonText, ctaUrlOverride) = await LoadTemplateAsync("NewUser");

            // Build context with per-template CTA settings
            var context = BuildNewUserContext(username, email ?? "N/A", settings, ctaButtonText, ctaUrlOverride);

            // Render subject and body
            var renderedSubject = await RenderEmailTemplateAsync(subject, context);
            var renderedBody = await RenderEmailTemplateAsync(body, context);

            await SendSystemNotificationAsync(renderedSubject, renderedBody, settings, ct);
            Log.Information("Sent new user notification for {Username}", username);
        }
        catch (Exception ex)
        {
            Log.Error("Error sending new user notification for {Username}: {Error}", username, ex.Message);
        }
    }

    /// <summary>
    /// Send notification for new API key
    /// </summary>
    public async Task SendNewApiKeyNotificationAsync(string keyName, CancellationToken ct = default)
    {
        try
        {
            var settings = await GetNotificationSettingsAsync(ct);
            if (settings == null || !settings.IsEnabled || !settings.NotifyOnNewApiKey)
            {
                return;
            }

            var (subject, body, ctaButtonText, ctaUrlOverride) = await LoadTemplateAsync("NewApiKey");

            // Build context with per-template CTA settings
            var context = BuildNewApiKeyContext(keyName, settings, ctaButtonText, ctaUrlOverride);

            // Render subject and body
            var renderedSubject = await RenderEmailTemplateAsync(subject, context);
            var renderedBody = await RenderEmailTemplateAsync(body, context);

            await SendSystemNotificationAsync(renderedSubject, renderedBody, settings, ct);
            Log.Information("Sent new API key notification for {KeyName}", keyName);
        }
        catch (Exception ex)
        {
            Log.Error("Error sending new API key notification for {KeyName}: {Error}", keyName, ex.Message);
        }
    }

    /// <summary>
    /// Send notification for new webhook
    /// </summary>
    public async Task SendNewWebhookNotificationAsync(string webhookName, CancellationToken ct = default)
    {
        try
        {
            var settings = await GetNotificationSettingsAsync(ct);
            if (settings == null || !settings.IsEnabled || !settings.NotifyOnNewWebhook)
            {
                return;
            }

            var (subject, body, ctaButtonText, ctaUrlOverride) = await LoadTemplateAsync("NewWebhook");

            // Build context with per-template CTA settings
            var context = BuildNewWebhookContext(webhookName, settings, ctaButtonText, ctaUrlOverride);

            // Render subject and body
            var renderedSubject = await RenderEmailTemplateAsync(subject, context);
            var renderedBody = await RenderEmailTemplateAsync(body, context);

            await SendSystemNotificationAsync(renderedSubject, renderedBody, settings, ct);
            Log.Information("Sent new webhook notification for {WebhookName}", webhookName);
        }
        catch (Exception ex)
        {
            Log.Error("Error sending new webhook notification for {WebhookName}: {Error}", webhookName, ex.Message);
        }
    }

    /// <summary>
    /// Queue an email approval notification with debouncing to prevent spam from rapid batch imports
    /// This method implements a 10-second debounce window - if multiple approvals are created within 10 seconds,
    /// only ONE notification is sent after the delay with the current total count
    /// </summary>
    public async Task QueueEmailApprovalNotificationAsync()
    {
        await _approvalNotificationLock.WaitAsync();
        try
        {
            // Cancel any existing pending notification
            _approvalNotificationCts?.Cancel();
            _approvalNotificationCts?.Dispose();

            // Create a new cancellation token for this debounce window
            _approvalNotificationCts = new CancellationTokenSource();
            var cts = _approvalNotificationCts;

            Log.Debug("Email approval notification queued with {Delay}s debounce",
                _approvalNotificationDebounceDelay.TotalSeconds);

            // Start debounce delay (fire and forget)
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(_approvalNotificationDebounceDelay, cts.Token);

                    // After delay, get the current pending count and check if notification should be sent
                    using var connection = new SqliteConnection(_connectionString);
                    await connection.OpenAsync();

                    var pendingCount = await connection.ExecuteScalarAsync<int>(
                        "SELECT COUNT(*) FROM PendingEmailApprovals WHERE Status = 'Pending'");

                    Log.Debug("Debounce delay completed, evaluating notification for {Count} pending approval(s)",
                        pendingCount);

                    await SendNewEmailApprovalNotificationAsync(pendingCount);
                }
                catch (TaskCanceledException)
                {
                    Log.Debug("Email approval notification was cancelled (another approval came in)");
                }
                catch (Exception ex)
                {
                    Log.Error("Error sending debounced email approval notification: {Error}", ex.Message);
                }
            });
        }
        finally
        {
            _approvalNotificationLock.Release();
        }
    }

    /// <summary>
    /// Send notification for new email approval items
    /// Uses database-persisted throttling to prevent excessive emails (cooldown configurable, default once per 24 hours)
    /// This ensures cooldown persists across application restarts
    /// </summary>
    public async Task SendNewEmailApprovalNotificationAsync(int pendingCount, CancellationToken ct = default)
    {
        try
        {
            if (pendingCount == 0)
            {
                Log.Debug("Skipping email approval notification because there are no pending items.");
                return;
            }

            var settings = await GetNotificationSettingsAsync(ct);
            if (settings == null || !settings.IsEnabled || !settings.NotifyOnNewEmailApproval)
            {
                return;
            }

            // Check database-persisted cooldown timestamp (survives app restarts)
            if (settings.NewEmailApprovalCooldownTimestamp.HasValue)
            {
                var timeSinceLastNotification = DateTime.UtcNow - settings.NewEmailApprovalCooldownTimestamp.Value;
                var cooldownPeriod = TimeSpan.FromHours(settings.NewEmailApprovalCooldownHours);

                if (timeSinceLastNotification < cooldownPeriod)
                {
                    var remainingTime = cooldownPeriod - timeSinceLastNotification;
                    Log.Debug("Email approval notification skipped due to cooldown period (last sent: {TimeSince} ago, cooldown: {Hours}h, remaining: {RemainingHours}h {RemainingMinutes}m)",
                        timeSinceLastNotification.ToString(@"hh\:mm\:ss"),
                        settings.NewEmailApprovalCooldownHours,
                        (int)remainingTime.TotalHours,
                        remainingTime.Minutes);
                    return;
                }
            }

            // Cooldown check passed - proceed with sending notification
            Log.Information("Sending email approval notification for {Count} pending approval(s) (cooldown check passed)",
                pendingCount);

            var (subject, body, ctaButtonText, ctaUrlOverride) = await LoadTemplateAsync("NewEmailApproval");

            // Build context with per-template CTA settings
            var context = BuildEmailApprovalContext(pendingCount, settings, ctaButtonText, ctaUrlOverride);

            // Render subject and body
            var renderedSubject = await RenderEmailTemplateAsync(subject, context);
            var renderedBody = await RenderEmailTemplateAsync(body, context);

            await SendSystemNotificationAsync(renderedSubject, renderedBody, settings, ct);

            // Update cooldown timestamp in database after successful send
            await UpdateEmailApprovalCooldownTimestampAsync(settings.Id, ct);

            Log.Information("Email approval notification sent successfully (next notification allowed in {Hours}h)",
                settings.NewEmailApprovalCooldownHours);
        }
        catch (Exception ex)
        {
            Log.Error("Error sending new email approval notification: {Error}", ex.Message);
        }
    }

    /// <summary>
    /// Send notification for database size threshold exceeded
    /// Uses throttling to prevent excessive emails (max once per hour)
    /// </summary>
    public async Task SendDatabaseSizeNotificationAsync(long currentSizeBytes, CancellationToken ct = default)
    {
        try
        {
            var settings = await GetNotificationSettingsAsync(ct);
            if (settings == null || !settings.IsEnabled || !settings.NotifyOnDatabaseSizeThreshold)
            {
                return;
            }

            if (currentSizeBytes <= settings.DatabaseSizeThresholdBytes)
            {
                return; // Size is under threshold
            }

            // Check throttling - max once per hour (expensive check, no need for frequent alerts)
            if (!_throttler.ShouldNotifyDatabaseSize())
            {
                Log.Debug("Database size notification throttled");
                return;
            }

            var thresholdMb = settings.DatabaseSizeThresholdBytes / (1024 * 1024);
            var currentMb = currentSizeBytes / (1024 * 1024);
            var excessMb = currentMb - thresholdMb;

            var (subject, body, ctaButtonText, ctaUrlOverride) = await LoadTemplateAsync("DatabaseSizeThreshold");

            // Build context with per-template CTA settings
            var context = BuildDatabaseSizeContext(thresholdMb, currentMb, excessMb, settings, ctaButtonText, ctaUrlOverride);

            // Render subject and body
            var renderedSubject = await RenderEmailTemplateAsync(subject, context);
            var renderedBody = await RenderEmailTemplateAsync(body, context);

            await SendSystemNotificationAsync(renderedSubject, renderedBody, settings, ct);
            Log.Information("Sent database size threshold notification ({CurrentMb}MB > {ThresholdMb}MB)",
                currentMb, thresholdMb);
        }
        catch (Exception ex)
        {
            Log.Error("Error sending database size notification: {Error}", ex.Message);
        }
    }

    /// <summary>
    /// Send a two-factor authentication OTP code to a specific user email address.
    /// Uses the configured system notification destination but overrides the recipient.
    /// </summary>
    public async Task<bool> SendMfaOtpEmailAsync(string recipientEmail, string otp, CancellationToken ct = default)
    {
        try
        {
            var settings = await GetNotificationSettingsAsync(ct);
            if (settings == null || settings.DestinationId <= 0)
            {
                Log.Warning("Cannot send MFA OTP email: notification settings not configured");
                return false;
            }

            var destination = await GetDestinationAsync(settings.DestinationId, ct);
            if (destination == null)
            {
                Log.Warning("Cannot send MFA OTP email: notification destination not found");
                return false;
            }

            var decryptedConfig = destination.ConfigurationJson;
            if (_encryptionService.IsEncrypted(decryptedConfig))
                decryptedConfig = _encryptionService.Decrypt(decryptedConfig);

            var emailConfig = JsonSerializer.Deserialize<EmailDestinationConfiguration>(decryptedConfig);
            if (emailConfig == null) return false;

            // Send directly to the user, not to system notification recipients
            emailConfig.ToAddresses = [recipientEmail];

            var message = new MimeKit.MimeMessage();
            message.From.Add(new MimeKit.MailboxAddress(emailConfig.FromName ?? "Reef", emailConfig.FromAddress));
            message.To.Add(MimeKit.MailboxAddress.Parse(recipientEmail));
            message.Subject = "[Reef] Your sign-in code";
            message.Body = new MimeKit.BodyBuilder
            {
                HtmlBody = await RenderEmailTemplateAsync(DefaultNotificationTemplates.MfaCode, new ScriptObject { ["Code"] = otp, ["EnableCTA"] = false })
            }.ToMessageBody();

            string providerType = emailConfig.EmailProvider?.ToLower() ?? "";
            if (string.IsNullOrEmpty(providerType))
            {
                if (!string.IsNullOrEmpty(emailConfig.ResendApiKey)) providerType = "resend";
                else if (!string.IsNullOrEmpty(emailConfig.SendGridApiKey)) providerType = "sendgrid";
                else providerType = "smtp";
            }

            IEmailProvider emailProvider = providerType switch
            {
                "resend" => new ResendEmailProvider(),
                "sendgrid" => new SendGridEmailProvider(),
                _ => new SmtpEmailProvider()
            };

            var result = await emailProvider.SendEmailAsync(message, emailConfig);
            if (!result.Success)
                Log.Warning("Failed to send MFA OTP email to {Email}: {Error}", recipientEmail, result.ErrorMessage);
            else
                Log.Information("MFA OTP email sent to {Email}", recipientEmail);

            return result.Success;
        }
        catch (Exception ex)
        {
            Log.Error("Error sending MFA OTP email to {Email}: {Error}", recipientEmail, ex.Message);
            return false;
        }
    }

    /// <summary>
    /// Core method to send system notification via EmailDestination
    /// </summary>
    private async Task SendSystemNotificationAsync(string subject, string body, NotificationSettings settings, CancellationToken ct = default)
    {
        try
        {
            var destination = await GetDestinationAsync(settings.DestinationId, ct);
            if (destination == null)
            {
                Log.Warning("Notification destination {DestinationId} not found or inactive", settings.DestinationId);
                return;
            }

            // Decrypt the destination configuration
            var decryptedConfig = destination.ConfigurationJson;

            // Check if configuration is encrypted before attempting decryption
            if (_encryptionService.IsEncrypted(decryptedConfig))
            {
                decryptedConfig = _encryptionService.Decrypt(decryptedConfig);
            }

            // Parse the email destination config
            var emailConfig = JsonSerializer.Deserialize<EmailDestinationConfiguration>(decryptedConfig);
            if (emailConfig == null)
            {
                Log.Warning("Failed to deserialize email destination configuration");
                return;
            }

            // Override recipients if specified in notification settings
            if (!string.IsNullOrWhiteSpace(settings.RecipientEmails))
            {
                emailConfig.ToAddresses = settings.RecipientEmails
                    .Split(';')
                    .Select(e => e.Trim())
                    .Where(e => !string.IsNullOrWhiteSpace(e))
                    .ToList();
            }

            // Validate that we have recipients
            if (emailConfig.ToAddresses == null || emailConfig.ToAddresses.Count == 0)
            {
                Log.Warning("No recipient addresses configured for notification destination");
                return;
            }

            // Properly construct the MimeMessage with all required fields
            var message = new MimeKit.MimeMessage();
            message.From.Add(new MimeKit.MailboxAddress(
                emailConfig.FromName ?? "Reef",
                emailConfig.FromAddress));

            // Add recipients
            foreach (var recipient in emailConfig.ToAddresses)
            {
                if (!string.IsNullOrWhiteSpace(recipient))
                {
                    try
                    {
                        message.To.Add(MimeKit.MailboxAddress.Parse(recipient.Trim()));
                    }
                    catch (Exception ex)
                    {
                        Log.Warning("Invalid recipient email address: {Email}: {Error}", recipient, ex.Message);
                    }
                }
            }

            // Set subject and body using BodyBuilder (matching EmailDestination pattern)
            message.Subject = subject;
            var bodyBuilder = new MimeKit.BodyBuilder
            {
                HtmlBody = body
            };
            message.Body = bodyBuilder.ToMessageBody();

            // Detect email provider (with fallback detection for backward compatibility)
            string providerType = emailConfig.EmailProvider?.ToLower() ?? "";

            // If EmailProvider is not set, detect from configuration fields
            if (string.IsNullOrEmpty(providerType))
            {
                if (!string.IsNullOrEmpty(emailConfig.ResendApiKey))
                {
                    providerType = "resend";
                }
                else if (!string.IsNullOrEmpty(emailConfig.SendGridApiKey))
                {
                    providerType = "sendgrid";
                }
                else
                {
                    providerType = "smtp";
                }
            }

            // Route to appropriate provider based on configuration
            IEmailProvider emailProvider = providerType switch
            {
                "resend" => new ResendEmailProvider(),
                "sendgrid" => new SendGridEmailProvider(),
                _ => new SmtpEmailProvider() // Default to SMTP
            };

            var result = await emailProvider.SendEmailAsync(message, emailConfig);

            if (!result.Success)
            {
                Log.Warning("Failed to send notification: {Error}", result.ErrorMessage);
            }
            else
            {
                Log.Information("System notification sent successfully: {Subject} to {RecipientCount} recipients",
                    subject, emailConfig.ToAddresses.Count);
            }
        }
        catch (Exception ex)
        {
            Log.Error("Error sending system notification: {Error}", ex.Message);
        }
    }

    private string FormatFileSize(long bytes)
    {
        string[] sizes = { "B", "KB", "MB", "GB", "TB" };
        double len = bytes;
        int order = 0;
        while (len >= 1024 && order < sizes.Length - 1)
        {
            order++;
            len = len / 1024;
        }
        return $"{len:0.##} {sizes[order]}";
    }

    /// <summary>
    /// Render email template using Scriban template engine
    /// </summary>
    private async Task<string> RenderEmailTemplateAsync(string template, ScriptObject context)
    {
        try
        {
            var scribanTemplate = Template.Parse(template);

            if (scribanTemplate.HasErrors)
            {
                var errors = string.Join("; ", scribanTemplate.Messages.Select(m => m.Message));
                Log.Warning("Template parsing error: {Errors}", errors);
                return template; // Return original if parsing fails
            }

            var templateContext = new TemplateContext
            {
                StrictVariables = false,
                EnableRelaxedMemberAccess = true
            };

            templateContext.PushGlobal(context);

            var rendered = await scribanTemplate.RenderAsync(templateContext);
            return rendered;
        }
        catch (Exception ex)
        {
            Log.Error("Error rendering email template with Scriban: {Error}", ex.Message);
            return template; // Return original template on error
        }
    }

    /// <summary>
    /// Add CTA variables to Scriban context
    /// </summary>
    private void AddCTAToContext(ScriptObject context, NotificationSettings settings, string? templateButtonText = null, string? templateUrlOverride = null)
    {
        // Enable CTA if either:
        // 1. Global EnableCTA is true, OR
        // 2. Template has its own URL override (template-level opt-in)
        var ctaUrl = templateUrlOverride ?? settings.CTAUrl ?? "";
        var enableCta = settings.EnableCTA || !string.IsNullOrWhiteSpace(templateUrlOverride);

        context["EnableCTA"] = enableCta && !string.IsNullOrWhiteSpace(ctaUrl);
        context["CTAButtonText"] = templateButtonText ?? "Open Dashboard";
        context["CTAUrl"] = ctaUrl;
    }

    /// <summary>
    /// Load template from database or fall back to hardcoded template
    /// Returns (subject, body, ctaButtonText, ctaUrlOverride)
    /// </summary>
    private async Task<(string subject, string body, string? ctaButtonText, string? ctaUrlOverride)> LoadTemplateAsync(string templateType)
    {
        try
        {
            var template = await _templateService.GetByTypeAsync(templateType);
            if (template != null)
            {
                return (template.Subject, template.HtmlBody, template.CTAButtonText, template.CTAUrlOverride);
            }
        }
        catch (Exception ex)
        {
            Log.Warning("Error loading template {TemplateType} from database, using fallback: {Error}", templateType, ex.Message);
        }

        var fallback = DefaultNotificationTemplates.Get(templateType)!;
        return (fallback.Subject, fallback.HtmlBody, null, null);
    }

    // Context builders for each notification type

    private ScriptObject BuildSuccessEmailContext(ProfileExecution execution, Profile profile, NotificationSettings settings, string? ctaButtonText = null, string? ctaUrlOverride = null)
    {
        var context = new ScriptObject();
        context["ProfileName"] = profile.Name;
        context["ProfileId"] = _ids.ToUlid(PublicIdTables.Profiles, profile.Id);
        context["ExecutionId"] = _ids.ToUlid(PublicIdTables.ProfileExecutions, execution.Id);
        context["StartedAt"] = execution.StartedAt;
        context["CompletedAt"] = execution.CompletedAt;
        context["ExecutionTime"] = execution.ExecutionTimeMs.HasValue
            ? $"{execution.ExecutionTimeMs.Value / 1000.0:F2}s"
            : "N/A";
        context["RowCount"] = execution.RowCount?.ToString() ?? "0";
        context["FileSize"] = execution.FileSizeBytes.HasValue
            ? FormatFileSize(execution.FileSizeBytes.Value)
            : "N/A";
        context["OutputPath"] = execution.OutputPath ?? "N/A";
        AddCTAToContext(context, settings, ctaButtonText, ctaUrlOverride);
        return context;
    }

    private ScriptObject BuildFailureEmailContext(ProfileExecution execution, Profile profile, NotificationSettings settings, string? ctaButtonText = null, string? ctaUrlOverride = null)
    {
        var context = new ScriptObject();
        context["ProfileName"] = profile.Name;
        context["ProfileId"] = _ids.ToUlid(PublicIdTables.Profiles, profile.Id);
        context["ExecutionId"] = _ids.ToUlid(PublicIdTables.ProfileExecutions, execution.Id);
        context["StartedAt"] = execution.StartedAt;
        context["CompletedAt"] = execution.CompletedAt;
        context["ErrorMessage"] = execution.ErrorMessage ?? "Unknown error";
        AddCTAToContext(context, settings, ctaButtonText, ctaUrlOverride);
        return context;
    }

    private ScriptObject BuildImportSuccessEmailContext(ImportProfileExecution execution, ImportProfile profile, NotificationSettings settings, string? ctaButtonText = null, string? ctaUrlOverride = null)
    {
        var context = new ScriptObject();
        context["ProfileName"] = profile.Name;
        context["ProfileId"] = _ids.ToUlid(PublicIdTables.ImportProfiles, profile.Id);
        context["ExecutionId"] = _ids.ToUlid(PublicIdTables.ImportProfileExecutions, execution.Id);
        context["StartedAt"] = execution.StartedAt;
        context["CompletedAt"] = execution.CompletedAt;
        context["ExecutionTime"] = execution.CompletedAt.HasValue
            ? $"{(execution.CompletedAt.Value - execution.StartedAt).TotalSeconds:F2}s"
            : "N/A";
        context["RowsImported"] = (execution.RowsInserted + execution.RowsUpdated).ToString();
        context["RowsFailed"] = execution.RowsFailed.ToString();
        AddCTAToContext(context, settings, ctaButtonText, ctaUrlOverride);
        return context;
    }

    private ScriptObject BuildImportFailureEmailContext(ImportProfileExecution execution, ImportProfile profile, NotificationSettings settings, string? ctaButtonText = null, string? ctaUrlOverride = null)
    {
        var context = new ScriptObject();
        context["ProfileName"] = profile.Name;
        context["ProfileId"] = _ids.ToUlid(PublicIdTables.ImportProfiles, profile.Id);
        context["ExecutionId"] = _ids.ToUlid(PublicIdTables.ImportProfileExecutions, execution.Id);
        context["StartedAt"] = execution.StartedAt;
        context["CompletedAt"] = execution.CompletedAt;
        context["ErrorMessage"] = execution.ErrorMessage ?? "Unknown error";
        AddCTAToContext(context, settings, ctaButtonText, ctaUrlOverride);
        return context;
    }

    private ScriptObject BuildJobSuccessContext(int jobId, string jobName, Dictionary<string, object> jobDetails, NotificationSettings settings, string? ctaButtonText = null, string? ctaUrlOverride = null)
    {
        var context = new ScriptObject();
        context["JobId"] = _ids.ToUlid("Jobs", jobId);
        context["JobName"] = jobName;
        foreach (var kvp in jobDetails)
        {
            context[kvp.Key] = kvp.Value;
        }
        AddCTAToContext(context, settings, ctaButtonText, ctaUrlOverride);
        return context;
    }

    private ScriptObject BuildJobFailureContext(int jobId, string jobName, string errorMessage, NotificationSettings settings, string? ctaButtonText = null, string? ctaUrlOverride = null)
    {
        var context = new ScriptObject();
        context["JobId"] = _ids.ToUlid("Jobs", jobId);
        context["JobName"] = jobName;
        context["ErrorMessage"] = errorMessage;
        AddCTAToContext(context, settings, ctaButtonText, ctaUrlOverride);
        return context;
    }

    private ScriptObject BuildNewUserContext(string username, string email, NotificationSettings settings, string? ctaButtonText = null, string? ctaUrlOverride = null)
    {
        var context = new ScriptObject();
        context["Username"] = username;
        context["Email"] = email;
        AddCTAToContext(context, settings, ctaButtonText, ctaUrlOverride);
        return context;
    }

    private ScriptObject BuildNewApiKeyContext(string keyName, NotificationSettings settings, string? ctaButtonText = null, string? ctaUrlOverride = null)
    {
        var context = new ScriptObject();
        context["KeyName"] = keyName;
        AddCTAToContext(context, settings, ctaButtonText, ctaUrlOverride);
        return context;
    }

    private ScriptObject BuildNewWebhookContext(string webhookName, NotificationSettings settings, string? ctaButtonText = null, string? ctaUrlOverride = null)
    {
        var context = new ScriptObject();
        context["WebhookName"] = webhookName;
        AddCTAToContext(context, settings, ctaButtonText, ctaUrlOverride);
        return context;
    }

    private ScriptObject BuildEmailApprovalContext(int pendingCount, NotificationSettings settings, string? ctaButtonText = null, string? ctaUrlOverride = null)
    {
        var context = new ScriptObject();
        context["PendingCount"] = pendingCount;
        context["Plural"] = pendingCount != 1 ? "s" : "";
        context["PluralVerb"] = pendingCount != 1 ? "are" : "is";
        context["PluralThem"] = pendingCount != 1 ? "them" : "it";
        context["NotificationTime"] = DateTime.UtcNow;
        AddCTAToContext(context, settings, ctaButtonText, ctaUrlOverride);
        return context;
    }

    private ScriptObject BuildDatabaseSizeContext(long thresholdMb, long currentMb, long excessMb, NotificationSettings settings, string? ctaButtonText = null, string? ctaUrlOverride = null)
    {
        var context = new ScriptObject();
        context["ThresholdMB"] = thresholdMb;
        context["CurrentMB"] = currentMb;
        context["ExcessMB"] = excessMb;
        AddCTAToContext(context, settings, ctaButtonText, ctaUrlOverride);
        return context;
    }
}

/// <summary>
/// Notification configuration model (kept for backward compatibility with profile-level notifications)
/// </summary>
public class NotificationConfig
{
    public string? OnSuccess { get; set; } // email, webhook, both, none
    public string? OnFailure { get; set; } // email, webhook, both, none
    public string[]? Emails { get; set; }
    public string? WebhookUrl { get; set; }
}
