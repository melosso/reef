using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Reef.Tests.Templates;

namespace Reef.Tests.Api;

// Runs the shipped GitHub digest example against a fake GitHub and a fake Resend relay
[Collection(ApiCollection.Name)]
public class GitHubDigestWorkflowTests(ReefApiFactory factory)
{
    private const string Example = "Workflow_-_GitHub_Open_Issues_Digest.Workflow.json";
    private const string Template = "Email_-_GitHub_Open_Issues_Digest.ScribanTemplate.html";

    [Fact(DisplayName = "Digest pages through rate limits and mails one digest through Resend")]
    public async Task DigestMailsThroughResend()
    {
        var ct = TestContext.Current.CancellationToken;
        var client = await factory.CreateAdminClientAsync();
        var templates = ScriptTemplateExamplesTests.FindTemplatesDir();
        var day = (int days) => DateTime.UtcNow.AddDays(-days).ToString("yyyy-MM-ddTHH:mm:ssZ");
        using var github = new MockHttpServer();
        var requests = new List<string>();
        github.Handle = (request, response) =>
        {
            lock (requests)
                requests.Add(request.Url!.PathAndQuery);
            if (requests.Count == 1)
            {
                response.StatusCode = 403;
                response.Headers["Retry-After"] = "1";
                return """{"message":"You have exceeded a secondary rate limit"}""";
            }
            response.ContentType = "application/json";
            if (request.QueryString["page"] != "2")
            {
                response.Headers["Link"] = $"<{github.BaseUrl}search/issues?q=org:your-org&page=2>; rel=\"next\", <{github.BaseUrl}search/issues?q=org:your-org&page=2>; rel=\"last\"";
                return Page(Item("Add export", "contributor", day(10), "pull/1"), Item("Own chore", "octocat", day(5), "issues/2"));
            }
            return Page(Item("Crash on <script>", "contributor", day(20), "issues/3"), Item("Stale issue", "contributor", day(240), "issues/4"));
        };
        using var resend = new MockHttpServer();
        resend.SetResponse(200, """{"id":"msg_1"}""");

        var templateId = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/templates", new
        {
            name = $"Digest {Guid.NewGuid():N}",
            type = "ScribanTemplate",
            outputFormat = "HTML",
            template = await File.ReadAllTextAsync(Path.Combine(templates, Template), ct)
        }, ct));
        var mailServerId = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/destinations", new
        {
            name = $"Resend {Guid.NewGuid():N}",
            type = "Email",
            configurationJson = JsonSerializer.Serialize(new { EmailProvider = "Resend", ResendApiKey = "re_test", ResendApiUrl = resend.BaseUrl + "api/send", FromAddress = "digest@example.com", FromName = "Reef" })
        }, ct));
        var workflow = (await File.ReadAllTextAsync(Path.Combine(templates, Example), ct))
            .Replace("https://api.github.com/", github.BaseUrl)
            .Replace("<github-token>", "github-token")
            .Replace("<resend-mail-server-id>", mailServerId)
            .Replace("<digest-template-id>", templateId);
        var created = JsonNode.Parse(workflow)!.AsObject();
        created["name"] = $"GitHub digest {Guid.NewGuid():N}";
        var workflowId = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/workflows", created, ct));

        var started = await client.PostAsync($"/api/workflows/{workflowId}/run?trigger=schedule", null, ct);
        started.EnsureSuccessStatusCode();
        var runId = (await started.Content.ReadFromJsonAsync<JsonObject>(ct))!["id"]!.GetValue<string>();
        var run = (await client.GetFromJsonAsync<JsonObject>($"/api/workflow-executions/{runId}", ct))!;

        run["status"]!.GetValue<string>().Should().Be("Success", run.ToJsonString());
        requests.Should().HaveCount(3, "the rate limited first page is retried, then the Link header leads to page 2");
        requests[2].Should().Contain("page=2");
        github.LastAuthorizationHeader.Should().Be("Bearer github-token");
        resend.RequestCount.Should().Be(1);
        resend.LastAuthorizationHeader.Should().Be("Bearer re_test");
        var mail = JsonNode.Parse(resend.LastRequestBody!)!;
        mail["to"]!.AsArray().Select(a => a!.GetValue<string>()).Should().Equal("you@example.com");
        mail["subject"]!.GetValue<string>().Should().Be("Your weekly GitHub overview: open issues & PRs");
        var html = mail["html"]!.GetValue<string>();
        var split = html.IndexOf("Open Issues", StringComparison.Ordinal);
        html[..split].Should().Contain("Add export").And.NotContain("Own chore");
        var issues = html[split..];
        issues.Should().Contain("Crash on &lt;script&gt;").And.NotContain("<script>").And.NotContain("Stale issue").And.Contain("acme/reef");
        issues.IndexOf("Crash on", StringComparison.Ordinal).Should().BeLessThan(issues.IndexOf("Own chore", StringComparison.Ordinal), "own items sort last");
    }

    [Fact]
    public async Task ResendRefusesNonHttpEndpoint()
    {
        var ct = TestContext.Current.CancellationToken;
        var client = await factory.CreateAdminClientAsync();
        var config = JsonSerializer.Serialize(new { EmailProvider = "Resend", ResendApiKey = "re_test", ResendApiUrl = "file:///etc/passwd", FromAddress = "digest@example.com" });

        var test = await client.PostAsJsonAsync("/api/destinations/test", new { type = "Email", configurationJson = config }, ct);

        (await test.Content.ReadAsStringAsync(ct)).Should().Contain("Resend API endpoint must be an absolute http or https URL");
    }

    private static string Page(params object[] items) => JsonSerializer.Serialize(new { total_count = 4, items });

    private static object Item(string title, string login, string created, string path) => new
    {
        id = path.GetHashCode(),
        title,
        state = "open",
        created_at = created,
        updated_at = created,
        repository_url = "https://api.github.com/repos/acme/reef",
        html_url = $"https://github.com/acme/reef/{path}",
        user = new { login, html_url = $"https://github.com/{login}" }
    };
}
