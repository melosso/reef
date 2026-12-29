using System.Net;
using System.Text.Json.Nodes;
using FluentAssertions;
using Reef.Tests.Destinations;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class AdminSettingsApiTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Theory(DisplayName = "An API key needs permissions that Reef can read")]
    [InlineData("{broken", HttpStatusCode.BadRequest)]
    [InlineData("[]", HttpStatusCode.BadRequest)]
    [InlineData("", HttpStatusCode.OK)]
    [InlineData("""{"write":true}""", HttpStatusCode.OK)]
    public async Task ApiKeyPermissions(string permissions, HttpStatusCode expected)
    {
        var admin = await factory.CreateAdminClientAsync();

        var response = await admin.PostAsJsonAsync("/api/admin/api-keys", new { name = $"key {Guid.NewGuid():N}", permissions }, _ct);

        response.StatusCode.Should().Be(expected);
        if (expected == HttpStatusCode.BadRequest)
            (await response.Content.ReadAsStringAsync(_ct)).Should().Contain("JSON");
    }

    [Fact(DisplayName = "A negative database size threshold is refused")]
    public async Task NegativeThreshold()
    {
        var admin = await factory.CreateAdminClientAsync();
        var destination = await EmailProfiles.IdOfAsync(await admin.PostAsJsonAsync("/api/destinations",
            new { name = $"Mail {Guid.NewGuid():N}", type = "Email", isActive = true, configurationJson = System.Text.Json.JsonSerializer.Serialize(EmailProfiles.Smtp(25)) }, _ct));

        var response = await admin.PostAsJsonAsync("/api/admin/notifications", new { destinationId = destination, databaseSizeThresholdBytes = -5, hash = "" }, _ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync(_ct)).Should().Contain("threshold");
    }

    [Fact(DisplayName = "Notification settings need an email destination")]
    public async Task MissingDestination()
    {
        var admin = await factory.CreateAdminClientAsync();

        var response = await admin.PostAsJsonAsync("/api/admin/notifications", new { destinationId = (string?)null, databaseSizeThresholdBytes = 1, hash = "" }, _ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest, await response.Content.ReadAsStringAsync(_ct));
        (await response.Content.ReadAsStringAsync(_ct)).Should().Contain("destination");
    }

    [Theory(DisplayName = "The test email reports what the mail server answers")]
    [InlineData(null, true)]
    [InlineData("550 5.1.1 mailbox unavailable", false)]
    public async Task TestEmail(string? refusal, bool success)
    {
        await using var smtp = new FakeSmtpServer(line => line.StartsWith("RCPT", StringComparison.OrdinalIgnoreCase) ? refusal : null);
        var admin = await factory.CreateAdminClientAsync();
        var destination = await EmailProfiles.IdOfAsync(await admin.PostAsJsonAsync("/api/destinations",
            new { name = $"Mail {Guid.NewGuid():N}", type = "Email", isActive = true, configurationJson = System.Text.Json.JsonSerializer.Serialize(EmailProfiles.Smtp(smtp.Port)) }, _ct));

        var response = await admin.PostAsJsonAsync("/api/admin/notifications/test", new { destinationId = destination, recipientEmails = "ops@example.com" }, _ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(_ct));
        var result = (await response.Content.ReadFromJsonAsync<JsonObject>(_ct))!;
        result["success"]!.GetValue<bool>().Should().Be(success);
        if (!success)
            result["message"]!.GetValue<string>().Should().Contain("mailbox unavailable");
    }
}
