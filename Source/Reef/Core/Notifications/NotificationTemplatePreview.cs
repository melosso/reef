using Reef.Core.Models;
using Scriban.Runtime;

namespace Reef.Core.Notifications;

public static class NotificationTemplatePreview
{
    public static async Task<NotificationPreview> RenderAsync(NotificationEmailTemplate draft, NotificationSettings settings)
    {
        if (string.IsNullOrWhiteSpace(draft.Subject) || string.IsNullOrWhiteSpace(draft.HtmlBody))
            throw new FormatException("Enter a subject and HTML body to preview the email.");

        var now = DateTime.UtcNow;
        var variables = new ScriptObject();
        switch (draft.TemplateType)
        {
            case "ProfileSuccess":
            case "ProfileFailure":
                variables["WorkflowName"] = variables["ProfileName"] = "Daily orders export";
                variables["ProfileId"] = "01JQGY8YP5VMC7BWHHCGCA5X69";
                variables["ExecutionId"] = "01JQGY9KRREZSYHKBC1HKS9XQJ";
                variables["StartedAt"] = now.AddSeconds(-4.25);
                variables["CompletedAt"] = now;
                if (draft.TemplateType == "ProfileSuccess")
                {
                    variables["ExecutionTime"] = "4.25s";
                    variables["RowCount"] = "1250";
                    variables["FileSize"] = "184 KB";
                    variables["OutputPath"] = "exports/orders.csv";
                }
                else variables["ErrorMessage"] = "The destination refused the upload of orders.csv.";
                break;
            case "JobSuccess":
            case "JobFailure":
                variables["JobId"] = "01JQGYA5897BJ7M6EYDE1QTPFE";
                variables["JobName"] = "Execution history cleanup";
                if (draft.TemplateType == "JobSuccess")
                {
                    variables["RowsProcessed"] = 320;
                    variables["Duration"] = 2.75;
                }
                else variables["ErrorMessage"] = "The database was busy. Cleanup timed out after 30 seconds.";
                break;
            case "NewUser":
                variables["Username"] = "alex";
                variables["Email"] = "alex@example.com";
                break;
            case "NewApiKey":
                variables["KeyName"] = "Reporting API";
                break;
            case "NewWebhook":
                variables["WebhookName"] = "Order received";
                break;
            case "NewEmailApproval":
                variables["PendingCount"] = 3;
                variables["Plural"] = "s";
                variables["PluralVerb"] = "are";
                variables["PluralThem"] = "them";
                variables["NotificationTime"] = now;
                break;
            case "DatabaseSizeThreshold":
                variables["ThresholdMB"] = 1024L;
                variables["CurrentMB"] = 1152L;
                variables["ExcessMB"] = 128L;
                break;
            default:
                throw new FormatException("Unknown notification type.");
        }

        NotificationTemplateRenderer.AddCTAToContext(variables, settings, draft.CTAButtonText, draft.CTAUrlOverride);
        return new(await NotificationTemplateRenderer.RenderAsync(draft.Subject, variables),
            await NotificationTemplateRenderer.RenderAsync(draft.HtmlBody, variables));
    }
}
