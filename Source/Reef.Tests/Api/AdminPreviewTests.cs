using System.Net;
using System.Text.Json.Nodes;
using FluentAssertions;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class AdminPreviewTests(ReefApiFactory factory)
{
    [Fact]
    public async Task AdminReadsTheRunningServersConfiguredLog()
    {
        var client = await factory.CreateAdminClientAsync();
        var page = await client.GetFromJsonAsync<JsonObject>("/api/admin/logs", TestContext.Current.CancellationToken);

        var file = page!["fileName"]!.GetValue<string>();
        File.Exists(Path.Combine(factory.DataFolder, "log", file)).Should().BeTrue();
        page["data"]!.AsArray().Should().NotBeEmpty();
        page["counts"]!["Information"]!.GetValue<int>().Should().BePositive();
    }

    [Fact]
    public async Task PreviewRendersTheDraftWithoutChangingTheStoredTemplate()
    {
        var ct = TestContext.Current.CancellationToken;
        var client = await factory.CreateAdminClientAsync();
        const string endpoint = "/api/admin/notification-templates/NewUser";
        var before = await client.GetStringAsync(endpoint, ct);
        var draft = new { subject = "Welcome {{ Username }}", htmlBody = "<p>{{ Email }}</p>" };

        var response = await client.PostAsJsonAsync(endpoint + "/preview", draft, ct);
        response.EnsureSuccessStatusCode();
        var rendered = await response.Content.ReadFromJsonAsync<JsonObject>(ct);

        rendered!["subject"]!.GetValue<string>().Should().Be("Welcome alex");
        rendered["htmlBody"]!.GetValue<string>().Should().Be("<p>alex@example.com</p>");
        (await client.GetStringAsync(endpoint, ct)).Should().Be(before);
        var invalid = await client.PostAsJsonAsync(endpoint + "/preview", new { subject = "Test", htmlBody = "{{ if }}" }, ct);
        invalid.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
