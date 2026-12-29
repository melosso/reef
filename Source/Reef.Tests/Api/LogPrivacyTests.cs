using FluentAssertions;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class LogPrivacyTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task SignInLogsTheUserIdAndNeverTheUsername()
    {
        var (username, _) = await factory.SeededAdminAsync();
        await factory.CreateAdminClientAsync();
        var failed = await factory.CreateClient().PostAsJsonAsync("/api/auth/login", new { username = "someone@example.com", password = "wrong" }, _ct);
        failed.IsSuccessStatusCode.Should().BeFalse();

        var log = await ReadLogAsync();
        log.Should().MatchRegex(@"User \\""[0-9A-HJKMNP-TV-Z]{26}\\"" logged in successfully");
        log.Should().NotContain(username).And.NotContain("someone@example.com");
    }

    private async Task<string> ReadLogAsync()
    {
        var text = "";
        foreach (var file in Directory.EnumerateFiles(Path.Combine(factory.DataFolder, "log"), "reef-*.log"))
        {
            using var reader = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
            text += await reader.ReadToEndAsync(_ct);
        }
        return text;
    }
}
