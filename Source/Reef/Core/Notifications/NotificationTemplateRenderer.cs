using Reef.Core.Models;
using Scriban;
using Scriban.Runtime;

namespace Reef.Core.Notifications;

public static class NotificationTemplateRenderer
{
    public static async Task<string> RenderAsync(string source, ScriptObject variables)
    {
        var template = Template.Parse(source);
        if (template.HasErrors)
            throw new FormatException(string.Join("; ", template.Messages.Select(m => m.Message)));

        var context = new TemplateContext { StrictVariables = false, EnableRelaxedMemberAccess = true };
        context.PushGlobal(variables);
        return await template.RenderAsync(context);
    }

    public static void AddCTAToContext(ScriptObject context, NotificationSettings settings, string? buttonText, string? urlOverride)
    {
        var url = urlOverride ?? settings.CTAUrl ?? "";
        var enabled = settings.EnableCTA || !string.IsNullOrWhiteSpace(urlOverride);
        context["EnableCTA"] = enabled && !string.IsNullOrWhiteSpace(url);
        context["CTAButtonText"] = buttonText ?? "Open Dashboard";
        context["CTAUrl"] = url;
    }
}
