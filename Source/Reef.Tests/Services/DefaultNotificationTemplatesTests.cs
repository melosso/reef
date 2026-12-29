using FluentAssertions;
using Reef.Core.Notifications;
using Scriban;
using Scriban.Runtime;

namespace Reef.Tests.Services;

public class DefaultNotificationTemplatesTests
{
    public static TheoryData<string> Types => new(DefaultNotificationTemplates.Types);

    [Theory]
    [MemberData(nameof(Types))]
    public void DefaultRendersWithEscapedValuesAndOptionalButton(string type)
    {
        var template = DefaultNotificationTemplates.Get(type)!;
        var body = Template.Parse(template.HtmlBody);
        body.HasErrors.Should().BeFalse(string.Join("; ", body.Messages));

        var withButton = Render(body, enableCta: true);
        var withoutButton = Render(body, enableCta: false);

        withButton.Should().Contain("https://reef.test/x").And.NotContain("<b>x</b>").And.NotContain("{{");
        withoutButton.Should().NotContain("https://reef.test/x");
        Template.Parse(template.Subject).HasErrors.Should().BeFalse();
    }

    [Fact]
    public void SignInCodeMailShowsTheCode()
    {
        var context = new TemplateContext();
        context.PushGlobal(new ScriptObject { ["Code"] = "482913", ["EnableCTA"] = false });

        Template.Parse(DefaultNotificationTemplates.MfaCode).Render(context).Should().Contain("482913");
    }

    private static string Render(Template body, bool enableCta)
    {
        var values = new ScriptObject { ["EnableCTA"] = enableCta, ["CTAUrl"] = "https://reef.test/x", ["CTAButtonText"] = "Open", ["NotificationTime"] = DateTime.UtcNow };
        foreach (var name in new[] { "WorkflowName", "JobName", "Username", "Email", "KeyName", "WebhookName", "ErrorMessage" })
            values[name] = "<b>x</b>";
        var context = new TemplateContext { StrictVariables = false };
        context.PushGlobal(values);
        return body.Render(context);
    }
}
