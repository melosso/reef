using Reef.Core.Models;
using L = Reef.Core.Notifications.SystemMailLayout;

namespace Reef.Core.Notifications;

/// <summary>Default subjects and bodies for system notification mails, used for seeding, reset and fallback</summary>
public static class DefaultNotificationTemplates
{
    public static readonly string[] Types =
    [
        "ProfileSuccess", "ProfileFailure", "JobSuccess", "JobFailure", "NewUser", "NewApiKey", "NewWebhook", "NewEmailApproval", "DatabaseSizeThreshold"
    ];

    public static readonly string MfaCode = L.Build(
        "Your Reef sign-in code",
        "Sign-in", L.Neutral,
        "Your sign-in code",
        "Enter this code to finish signing in. It expires in 5 minutes.",
        L.Code("{{ Code }}"),
        "If you did not try to sign in, ignore this mail and change your password.",
        settingsFooter: false);

    public static NotificationEmailTemplate? Get(string templateType)
    {
        var (subject, cta, body) = templateType switch
        {
            "ProfileSuccess" => (
                "[Reef] {{ WorkflowName }} ran successfully",
                "View execution",
                L.Build("{{ WorkflowName | html.escape }} ran successfully.", "Workflow", L.Ok,
                    "Workflow run succeeded",
                    "<strong style=\"color:#14213D;\">{{ WorkflowName | html.escape }}</strong> finished without errors.",
                    L.Details(("Execution", "{{ ExecutionId }}", true), ("Duration", "{{ ExecutionTime }}", true),
                        ("Rows", "{{ RowCount }}", true), ("File size", "{{ FileSize }}", true)))),
            "ProfileFailure" => (
                "[Reef] {{ WorkflowName }} failed",
                "View execution",
                L.Build("{{ WorkflowName | html.escape }} failed.", "Workflow", L.Err,
                    "Workflow run failed",
                    "<strong style=\"color:#14213D;\">{{ WorkflowName | html.escape }}</strong> stopped with an error.",
                    L.Error("{{ ErrorMessage | html.escape }}") + L.Details(("Execution", "{{ ExecutionId }}", true)))),
            "JobSuccess" => (
                "[Reef] Job {{ JobName }} completed",
                "View job",
                L.Build("Job {{ JobName | html.escape }} completed.", "Job", L.Ok,
                    "Job completed",
                    "<strong style=\"color:#14213D;\">{{ JobName | html.escape }}</strong> finished without errors.",
                    L.Details(("Job", "{{ JobId }}", true)))),
            "JobFailure" => (
                "[Reef] Job {{ JobName }} failed",
                "View job",
                L.Build("Job {{ JobName | html.escape }} failed.", "Job", L.Err,
                    "Job failed",
                    "<strong style=\"color:#14213D;\">{{ JobName | html.escape }}</strong> stopped with an error.",
                    L.Error("{{ ErrorMessage | html.escape }}") + L.Details(("Job", "{{ JobId }}", true)))),
            "NewUser" => (
                "[Reef] New user: {{ Username }}",
                "View users",
                L.Build("User {{ Username | html.escape }} was created.", "Account", L.Neutral,
                    "New user created",
                    "A user account was added to Reef.",
                    L.Details(("Username", "{{ Username | html.escape }}", false), ("Email", "{{ Email | html.escape }}", false)),
                    "If you did not expect this account, turn it off under Admin, Users.")),
            "NewApiKey" => (
                "[Reef] New API key: {{ KeyName }}",
                "Manage API keys",
                L.Build("API key {{ KeyName | html.escape }} was created.", "Security", L.Neutral,
                    "New API key created",
                    "An API key was added to Reef. It grants access to the API until it is revoked.",
                    L.Details(("Key name", "{{ KeyName | html.escape }}", false)),
                    "If you did not expect this key, revoke it under Admin, API keys.")),
            "NewWebhook" => (
                "[Reef] New webhook: {{ WebhookName }}",
                "Manage webhooks",
                L.Build("Webhook {{ WebhookName | html.escape }} was created.", "Security", L.Neutral,
                    "New webhook created",
                    "A webhook was added to Reef.",
                    L.Details(("Webhook", "{{ WebhookName | html.escape }}", false)))),
            "NewEmailApproval" => (
                "[Reef] {{ PendingCount }} email{{ Plural }} waiting for approval",
                "Review approvals",
                L.Build("{{ PendingCount }} email{{ Plural }} waiting for approval.", "Approvals", L.Warn,
                    "{{ PendingCount }} email{{ Plural }} waiting for approval",
                    "Reef holds {{ PluralThem }} until someone approves or rejects {{ PluralThem }}.",
                    L.Details(("Pending", "{{ PendingCount }}", true),
                        ("Checked at (UTC)", "{{ NotificationTime | date.to_string '%Y-%m-%d %H:%M' }}", true)))),
            "DatabaseSizeThreshold" => (
                "[Reef] Database size over threshold",
                "View system status",
                L.Build("The Reef database is {{ ExcessMB }} MB over its threshold.", "Storage", L.Err,
                    "Database size over threshold",
                    "The Reef database is larger than the configured threshold.",
                    L.Details(("Current size", "{{ CurrentMB }} MB", true), ("Threshold", "{{ ThresholdMB }} MB", true),
                        ("Over by", "{{ ExcessMB }} MB", true)),
                    "Delete old executions, add storage, or raise the threshold under Admin, Notifications.")),
            _ => ("", "", "")
        };

        return subject.Length == 0 ? null : new NotificationEmailTemplate
        {
            TemplateType = templateType,
            Subject = subject,
            HtmlBody = body,
            IsDefault = true,
            CTAButtonText = cta,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
    }
}
