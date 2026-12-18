using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MimeKit;
using Reef.Core.Services;
using Serilog;

namespace Reef.Core.Destinations;

/// <summary>
/// Resend email provider - sends emails via Resend API
/// </summary>
public class ResendEmailProvider : IEmailProvider
{
    private static Serilog.ILogger Log => Serilog.Log.ForContext<ResendEmailProvider>();
    private const string ResendApiUrl = "https://api.resend.com/emails";

    // Self hosted relays that speak the Resend api replace the default endpoint
    public static string Endpoint(EmailDestinationConfiguration config) =>
        string.IsNullOrWhiteSpace(config.ResendApiUrl) ? ResendApiUrl : config.ResendApiUrl.Trim();

    public static string? EndpointError(EmailDestinationConfiguration config) =>
        Uri.TryCreate(Endpoint(config), UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http"
            ? null
            : "Resend API endpoint must be an absolute http or https URL";

    // Rate limiter: 2 requests per second (Resend API limit)
    private static readonly RateLimiter RateLimiter = new RateLimiter(requestsPerSecond: 2.0, burstSize: 1);

    /// <summary>
    /// Partially mask email address for logging
    /// </summary>
    private static string MaskEmailForLog(string email)
    {
        if (string.IsNullOrEmpty(email) || !email.Contains("@"))
            return "***@***";

        var parts = email.Split('@');
        if (parts.Length != 2)
            return "***@***";

        var localPart = parts[0];
        var domain = parts[1];

        if (localPart.Length <= 2)
            return $"**@{domain}";

        var maskedLocal = localPart[0].ToString() + new string('*', localPart.Length - 2) + localPart[^1];
        return $"{maskedLocal}@{domain}";
    }

    /// <summary>
    /// Extract email address from "Name;email@address.com" format
    /// </summary>
    private static string ExtractEmailAddress(string emailString)
    {
        if (string.IsNullOrWhiteSpace(emailString))
            return emailString;

        var parts = emailString.Split(';');
        return parts.Length > 1 ? parts[^1].Trim() : emailString.Trim();
    }

    /// <summary>
    /// Extract display name from "Name;email@address.com" format
    /// </summary>
    private static string? ExtractDisplayName(string emailString)
    {
        if (string.IsNullOrWhiteSpace(emailString))
            return null;

        var parts = emailString.Split(';');
        if (parts.Length <= 1)
            return null;

        var name = parts[0].Trim();
        return string.IsNullOrEmpty(name) ? null : name;
    }

    /// <summary>
    /// Send email message via Resend API with rate limiting and retry logic
    /// </summary>
    public async Task<(bool Success, string? FinalPath, string? ErrorMessage)> SendEmailAsync(
        MimeMessage message,
        EmailDestinationConfiguration config)
    {
        try
        {
            // Validate Resend configuration
            if (string.IsNullOrEmpty(config.ResendApiKey))
            {
                return (false, null, "Resend API key is required");
            }
            if (EndpointError(config) is { } endpointError)
            {
                return (false, null, endpointError);
            }

            var maskedRecipients = string.Join(", ", message.To.OfType<MailboxAddress>().Select(r => MaskEmailForLog(r.Address)));
            Log.Information("Sending email via Resend to {Recipients}", maskedRecipients);

            // Read file attachment
            byte[]? attachmentData = null;
            string? attachmentFileName = null;

            if (message.Attachments.Any())
            {
                var attachment = message.Attachments.First();
                if (attachment is MimePart mimePart && mimePart.Content is not null)
                {
                    using (var memoryStream = new MemoryStream())
                    {
                        mimePart.Content.DecodeTo(memoryStream);
                        attachmentData = memoryStream.ToArray();
                        attachmentFileName = mimePart.FileName ?? "attachment";
                    }
                }
            }

            // Prepare Resend request - use recipients from MimeMessage (they're already parsed)
            // Resend API expects "to" and "cc" as string arrays with format "Name <email@address.com>" or just "email@address.com"
            var resendRequest = new ResendEmailRequest
            {
                From = $"{config.FromName} <{config.FromAddress}>",
                To = message.To.OfType<MailboxAddress>().Select(r =>
                    string.IsNullOrEmpty(r.Name) ? r.Address : $"{r.Name} <{r.Address}>"
                ).ToArray(),
                Cc = message.Cc.OfType<MailboxAddress>().Select(c =>
                    string.IsNullOrEmpty(c.Name) ? c.Address : $"{c.Name} <{c.Address}>"
                ).ToArray(),
                Subject = message.Subject,
                Html = message.HtmlBody,
                Text = message.TextBody,
                ReplyTo = (message.ReplyTo.FirstOrDefault() as MailboxAddress)?.Address
            };

            // Add attachment if present
            if (attachmentData != null && attachmentFileName != null)
            {
                resendRequest.Attachments = new[]
                {
                    new ResendAttachment
                    {
                        Filename = attachmentFileName,
                        Content = Convert.ToBase64String(attachmentData)
                    }
                };
            }

            // Send with retry logic and rate limiting
            return await SendWithRetryAsync(resendRequest, config, message);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to send email via Resend: {Error}", ex.Message);
            return (false, null, $"Resend send failed: {ex.Message}");
        }
    }

    private static async Task<(bool Success, string? FinalPath, string? ErrorMessage)> SendWithRetryAsync(
        ResendEmailRequest request,
        EmailDestinationConfiguration config,
        MimeMessage message)
    {
        try
        {
            await RateLimiter.AcquireAsync(tokensNeeded: 1);
            using var response = await EmailApiClient.SendAsync(() => new HttpRequestMessage(HttpMethod.Post, Endpoint(config))
            {
                Headers = { Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", config.ResendApiKey) },
                Content = new StringContent(JsonSerializer.Serialize(request, ResendJsonContext.Default.ResendEmailRequest), Encoding.UTF8, "application/json")
            }, config.TimeoutSeconds);

            if (!response.IsSuccessStatusCode)
            {
                var errorContent = await response.Content.ReadAsStringAsync();
                Log.Error("Resend API error ({StatusCode}): {Error}", response.StatusCode, errorContent);
                return (false, null, $"Resend API error: {response.StatusCode} - {errorContent}");
            }

            var jsonString = await response.Content.ReadAsStringAsync();
            var responseData = JsonSerializer.Deserialize(jsonString, ResendJsonContext.Default.ResendEmailResponse);
            var recipients = string.Join(", ", message.To.OfType<MailboxAddress>().Select(r => r.Address));
            var maskedRecipientsForLog = string.Join(", ", message.To.OfType<MailboxAddress>().Select(r => MaskEmailForLog(r.Address)));

            Log.Information("Email sent successfully via Resend (MessageId: {MessageId}) to {Recipients}",
            responseData?.Id, maskedRecipientsForLog);

            return (true, $"Email sent to {recipients} (ID: {responseData?.Id})", null);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error sending email via Resend: {Error}", ex.Message);
            return (false, null, $"Resend send failed: {ex.Message}");
        }
    }

    // A sending-only key cannot list domains: Resend answers restricted_api_key, which still proves the key is valid
    public async Task<string?> VerifyAsync(EmailDestinationConfiguration config, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(config.ResendApiKey))
            return "Resend API key is required";
        if (EndpointError(config) is { } endpointError)
            return endpointError;
        // shortcut: relays have no domains route to probe, the first send reports a rejected key, add a relay check when one is standardised
        if (Endpoint(config) != ResendApiUrl)
            return null;
        try
        {
            using var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(Math.Max(5, config.TimeoutSeconds)) };
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.resend.com/domains");
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", config.ResendApiKey);
            using var response = await httpClient.SendAsync(request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            return response.IsSuccessStatusCode || body.Contains("restricted_api_key", StringComparison.Ordinal)
                ? null
                : $"Resend check failed: {(int)response.StatusCode} {body}";
        }
        catch (Exception ex)
        {
            return $"Resend check failed: {ex.Message}";
        }
    }
}

[JsonSerializable(typeof(ResendEmailRequest))]
[JsonSerializable(typeof(ResendEmailResponse))]
[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
internal partial class ResendJsonContext : JsonSerializerContext { }

// Resend API wire models
internal sealed class ResendEmailRequest
{
    [JsonPropertyName("from")]
    public string? From { get; set; }

    [JsonPropertyName("to")]
    public string[]? To { get; set; }

    [JsonPropertyName("cc")]
    public string[]? Cc { get; set; }

    [JsonPropertyName("subject")]
    public string? Subject { get; set; }

    [JsonPropertyName("html")]
    public string? Html { get; set; }

    [JsonPropertyName("text")]
    public string? Text { get; set; }

    [JsonPropertyName("reply_to")]
    public string? ReplyTo { get; set; }

    [JsonPropertyName("attachments")]
    public ResendAttachment[]? Attachments { get; set; }
}

internal sealed class ResendAttachment
{
    [JsonPropertyName("filename")]
    public string? Filename { get; set; }

    [JsonPropertyName("content")]
    public string? Content { get; set; }
}

internal sealed class ResendEmailResponse
{
    [JsonPropertyName("id")]
    public string? Id { get; set; }
}
