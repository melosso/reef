using System.Net;
using System.Text.Json.Nodes;
using FluentAssertions;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Reef.Core.Mcp.Models;
using Reef.Core.Security;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class McpApiTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task AdminControlsClientAccessToWorkflowsAndContext()
    {
        using var admin = await factory.CreateAdminClientAsync();
        using var client = factory.CreateClient();
        var initial = (await admin.GetFromJsonAsync<McpSettings>("/api/admin/mcp", _ct))!;
        (await client.GetAsync("/mcp", _ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        var key = await admin.PostAsJsonAsync("/api/admin/api-keys", new { name = "MCP client", permissions = ApiKeyAuthenticationHandler.McpPermissions }, _ct);
        var credential = (await key.Content.ReadFromJsonAsync<JsonObject>(_ct))!;
        var draft = new { name = $"MCP {Guid.NewGuid():N}", nodes = new[] { new { id = "start", type = "manual" } }, edges = Array.Empty<object>() };
        var id = await EmailProfiles.IdOfAsync(await admin.PostAsJsonAsync("/api/workflows", draft, _ct));
        var settings = initial with { Enabled = true, Workflows = new() { [id] = true }, SharePreferences = true, Preferences = ["Use CSV"] };
        try
        {
            (await admin.PutAsJsonAsync("/api/admin/mcp", settings, _ct)).EnsureSuccessStatusCode();
            (await admin.PutAsJsonAsync("/api/admin/mcp", initial, _ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await client.PostAsJsonAsync("/mcp", new { }, _ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            client.DefaultRequestHeaders.Add("X-Api-Key", credential["apiKey"]!.GetValue<string>());
            (await client.GetAsync("/api/workflows", _ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            client.DefaultRequestHeaders.Remove("X-Api-Key");
            client.DefaultRequestHeaders.Authorization = new("Bearer", credential["apiKey"]!.GetValue<string>());
            var transport = new HttpClientTransport(new() { Endpoint = new Uri(client.BaseAddress!, "mcp"), TransportMode = HttpTransportMode.StreamableHttp }, client);
            await using var mcp = await McpClient.CreateAsync(transport, cancellationToken: _ct);
            const string custom = "---\nname: order-review\ndescription: Check order totals.\n---\nReview each total.";
            var version = (await admin.GetFromJsonAsync<McpSettings>("/api/admin/mcp", _ct))!.Revision;
            var upload = await admin.PostAsJsonAsync("/api/admin/mcp/skills", new McpSkillUpdate(version, null, custom), _ct);
            upload.EnsureSuccessStatusCode();
            var entry = await mcp.SendRequestAsync(new JsonRpcRequest
            {
                Method = "skills/get",
                Params = new JsonObject { ["uri"] = "skill://reef/order-review/SKILL.md" }
            }, _ct);
            entry.Result!["skill"]!["frontmatter"]!["description"]!.ToString().Should().Be("Check order totals.");
            var uploaded = await mcp.ReadResourceAsync("skill://reef/order-review/SKILL.md", cancellationToken: _ct);
            uploaded.Contents.OfType<TextResourceContents>().Single().Text.Should().Be(custom);
            var discovery = await mcp.SendRequestAsync(new JsonRpcRequest { Method = "skills/list" }, _ct);
            discovery.Result!.ToJsonString().Should().Contain("skill://reef/reef-workflows/SKILL.md");
            var resource = await mcp.ReadResourceAsync("skill://reef/reef-workflows/SKILL.md", cancellationToken: _ct);
            resource.Contents.OfType<TextResourceContents>().Single().Text.Should().Contain("name: reef-workflows");
            (await mcp.ListToolsAsync(cancellationToken: _ct)).Select(t => t.Name).Should().Contain("run_workflow");
            var list = await mcp.CallToolAsync("list_workflows", cancellationToken: _ct);
            list.Content.OfType<TextContentBlock>().Select(t => t.Text).Should().Contain(t => t.Contains(id));
            var context = await mcp.CallToolAsync("get_context", cancellationToken: _ct);
            context.Content.OfType<TextContentBlock>().Single().Text.Should().Contain("Use CSV");
            var args = new Dictionary<string, object?> { ["workflowId"] = id };
            var run = await mcp.CallToolAsync("run_workflow", args, cancellationToken: _ct);
            run.Content.OfType<TextContentBlock>().Single().Text.Should().Contain("executionId");
            var draftArgs = new Dictionary<string, object?> { ["draft"] = new { name = $"Draft {Guid.NewGuid():N}", draft.nodes, draft.edges, active = true } };
            (await mcp.CallToolAsync("create_workflow_draft", draftArgs, cancellationToken: _ct)).IsError.Should().BeTrue();
            var current = (await admin.GetFromJsonAsync<McpSettings>("/api/admin/mcp", _ct))!;
            (await admin.PutAsJsonAsync("/api/admin/mcp", current with { AllowDrafts = true }, _ct)).EnsureSuccessStatusCode();
            var result = await mcp.CallToolAsync("create_workflow_draft", draftArgs, cancellationToken: _ct);
            var draftId = JsonNode.Parse(result.Content.OfType<TextContentBlock>().Single().Text)!.AsObject()["id"]!.GetValue<string>();
            var graph = await admin.GetFromJsonAsync<JsonObject>($"/api/workflows/{draftId}", _ct);
            graph!["active"]!.GetValue<bool>().Should().BeFalse();
            (await admin.DeleteAsync($"/api/workflows/{draftId}", _ct)).EnsureSuccessStatusCode();
            current = (await admin.GetFromJsonAsync<McpSettings>("/api/admin/mcp", _ct))!;
            (await admin.PutAsJsonAsync("/api/admin/mcp", current with { Workflows = [], SharePreferences = false }, _ct)).EnsureSuccessStatusCode();
            (await mcp.CallToolAsync("run_workflow", args, cancellationToken: _ct)).IsError.Should().BeTrue();
            (await mcp.CallToolAsync("get_context", cancellationToken: _ct)).Content.OfType<TextContentBlock>().Single().Text.Should().Contain("Use CSV");
            var refused = await mcp.CallToolAsync("add_preference", new Dictionary<string, object?> { ["preference"] = "Use XML" }, cancellationToken: _ct);
            refused.Content.OfType<TextContentBlock>().Single().Text.Should().Contain("Add preferences is turned off");
            (await admin.DeleteAsync($"/api/admin/api-keys/{credential["id"]}", _ct)).EnsureSuccessStatusCode();
            (await client.PostAsJsonAsync("/mcp", new { }, _ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }
        finally
        {
            var current = (await admin.GetFromJsonAsync<McpSettings>("/api/admin/mcp", _ct))!;
            (await admin.PutAsJsonAsync("/api/admin/mcp", initial with { Revision = current.Revision }, _ct)).EnsureSuccessStatusCode();
            await admin.DeleteAsync($"/api/workflows/{id}", _ct);
        }
    }

    [Theory]
    [InlineData("http://localhost:3000", true)]
    [InlineData("https://evil.example", false)]
    public async Task BrowserClientsNeedAConfiguredOrigin(string origin, bool allowed)
    {
        using var admin = await factory.CreateAdminClientAsync();
        var initial = (await admin.GetFromJsonAsync<McpSettings>("/api/admin/mcp", _ct))!;
        (await admin.PutAsJsonAsync("/api/admin/mcp", initial with { Enabled = true }, _ct)).EnsureSuccessStatusCode();
        try
        {
            using var client = factory.CreateClient();
            using var preflight = new HttpRequestMessage(HttpMethod.Options, "/mcp");
            preflight.Headers.Add("Origin", origin);
            preflight.Headers.Add("Access-Control-Request-Method", "POST");
            var answer = await client.SendAsync(preflight, _ct);
            answer.Headers.Contains("Access-Control-Allow-Origin").Should().Be(allowed);
            using var call = new HttpRequestMessage(HttpMethod.Post, "/mcp") { Content = JsonContent.Create(new { }) };
            call.Headers.Add("Origin", origin);
            (await client.SendAsync(call, _ct)).StatusCode.Should().Be(allowed ? HttpStatusCode.Unauthorized : HttpStatusCode.Forbidden);
        }
        finally
        {
            var current = (await admin.GetFromJsonAsync<McpSettings>("/api/admin/mcp", _ct))!;
            (await admin.PutAsJsonAsync("/api/admin/mcp", initial with { Revision = current.Revision }, _ct)).EnsureSuccessStatusCode();
        }
    }
}
