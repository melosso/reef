using FluentAssertions;
using Reef.Core.Models;
using Reef.Core.Notifications;

namespace Reef.Tests.Services;

public sealed class NotificationTemplatePreviewTests
{
    [Theory]
    [InlineData("ProfileSuccess", "1250")]
    [InlineData("ProfileFailure", "orders.csv")]
    [InlineData("JobSuccess", "Execution history cleanup")]
    [InlineData("JobFailure", "Cleanup timed out")]
    [InlineData("NewUser", "alex@example.com")]
    [InlineData("NewApiKey", "Reporting API")]
    [InlineData("NewWebhook", "Order received")]
    [InlineData("NewEmailApproval", "3 emails")]
    [InlineData("DatabaseSizeThreshold", "1152 MB")]
    public async Task RendersDefaultEmailWithMatchingEventData(string type, string expected)
    {
        var draft = DefaultNotificationTemplates.Get(type)!;
        var preview = await NotificationTemplatePreview.RenderAsync(draft, new NotificationSettings());

        preview.Subject.Should().NotBeNullOrWhiteSpace().And.NotContain("{{");
        preview.HtmlBody.Should().Contain(expected).And.NotContain("{{");
    }

    [Fact]
    public async Task RendersDraftExpressionsAndUsesTheButtonOverride()
    {
        var draft = DefaultNotificationTemplates.Get("JobSuccess")!;
        draft.Subject = "{{ JobName }} in {{ Duration }}s";
        draft.HtmlBody = "{{ if EnableCTA }}{{ CTAButtonText }} {{ CTAUrl }} {{ RowsProcessed + 1 }}{{ end }}";
        draft.CTAButtonText = "Open job";
        draft.CTAUrlOverride = "https://example.com/jobs";
        var preview = await NotificationTemplatePreview.RenderAsync(draft, new NotificationSettings());

        preview.Subject.Should().Be("Execution history cleanup in 2.75s");
        preview.HtmlBody.Should().Be("Open job https://example.com/jobs 321");
    }

    [Fact]
    public async Task RejectsInvalidDrafts()
    {
        var draft = DefaultNotificationTemplates.Get("NewUser")!;
        draft.HtmlBody = "{{ if }}";
        var render = () => NotificationTemplatePreview.RenderAsync(draft, new NotificationSettings());

        await render.Should().ThrowAsync<FormatException>();
    }
}
