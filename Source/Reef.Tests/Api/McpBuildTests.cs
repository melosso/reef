using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FluentAssertions;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Reef.Core.Mcp.Models;
using Reef.Core.Security;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public partial class McpBuildTests(ReefApiFactory factory)
{
    private static readonly string[] ChangeTools = ["test_step", "update_workflow", "create_workflow_draft", "add_preference"];
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private readonly string _keyName = $"MCP {Guid.NewGuid():N}";

    [Theory]
    [InlineData("""{"AllowScripts":true}""", true)]
    [InlineData("""{"AllowScripts":false}""", false)]
    [InlineData("""{"AllowCode":true}""", true)]
    public void McpSettings_SavedByOlderRelease_KeepsTheValue(string saved, bool expected)
    {
        var settings = System.Text.Json.JsonSerializer.Deserialize<McpSettings>(saved)!;
        settings.AllowCode.Should().Be(expected);
        System.Text.Json.JsonSerializer.Serialize(settings).Should().NotContain("AllowScripts");
    }

    [Fact]
    public async Task ClientBuildsTestsRunsAndVerifiesADraft()
    {
        using var admin = await factory.CreateAdminClientAsync();
        var connection = await CreateConnectionAsync(admin);
        await WithClientAsync(admin, async mcp =>
        {
            var resources = await CallAsync(mcp, "list_resources");
            resources["connections"]!.AsArray().Select(c => c!["id"]!.GetValue<string>()).Should().Contain(connection);
            resources.ToJsonString().Should().NotContain("Data Source");

            var draft = new JsonObject
            {
                ["name"] = $"Built {Guid.NewGuid():N}",
                ["nodes"] = new JsonArray(Node("start", "manual"), Node("orders", "query", new() { ["ConnectionId"] = connection, ["Query"] = "SELECT 1 AS id, 5 AS total UNION ALL SELECT 2, 50" })),
                ["edges"] = new JsonArray(new JsonObject { ["from"] = "start", ["to"] = "orders" })
            };
            var id = (await CallAsync(mcp, "create_workflow_draft", ("draft", draft.DeepClone())))["id"]!.GetValue<string>();

            (await CallAsync(mcp, "test_step", ("workflowId", id), ("stepId", "orders")))["outputs"]!["main"]!["total"]!.GetValue<int>().Should().Be(2);

            var workflow = (await CallAsync(mcp, "get_workflow", ("workflowId", id))).AsObject();
            workflow["nodes"]!.AsArray().Add(Node("large", "if", new() { ["Column"] = "total", ["Operator"] = "greaterThan", ["Value"] = "10" }));
            workflow["edges"]!.AsArray().Add(new JsonObject { ["from"] = "orders", ["to"] = "large" });
            (await CallAsync(mcp, "validate_workflow", ("draft", workflow.DeepClone())))["valid"]!.GetValue<bool>().Should().BeTrue();
            var stale = workflow.DeepClone();
            await CallAsync(mcp, "update_workflow", ("workflowId", id), ("draft", workflow.DeepClone()));
            (await ErrorAsync(mcp, "update_workflow", ("workflowId", id), ("draft", stale))).Should().Contain("get_workflow");

            var run = await CallAsync(mcp, "run_workflow", ("workflowId", id), ("triggerId", "start"));
            run["status"]!.GetValue<string>().Should().Be("Success");
            (await CallAsync(mcp, "list_executions", ("workflowId", id))).AsArray().Should().ContainSingle();
            var steps = (await CallAsync(mcp, "get_execution", ("executionId", run["executionId"]!.DeepClone())))["steps"]!.AsArray();
            var large = steps.Single(s => s!["stepId"]!.GetValue<string>() == "large")!;
            large["input"]!.ToJsonString().Should().Contain("50");
            large["output"]!["true"]!["items"]!.AsArray().Should().ContainSingle();

            (await admin.PutAsJsonAsync($"/api/workflows/{id}/active", new { active = true }, _ct)).EnsureSuccessStatusCode();
            var active = await CallAsync(mcp, "get_workflow", ("workflowId", id));
            (await ErrorAsync(mcp, "update_workflow", ("workflowId", id), ("draft", active))).Should().Contain("turned on");
            (await admin.DeleteAsync($"/api/workflows/{id}", _ct)).EnsureSuccessStatusCode();
        });
    }

    [Fact]
    public async Task ClientCannotReachAnUnsharedWorkflowOrBuildCodeSteps()
    {
        using var admin = await factory.CreateAdminClientAsync();
        var hidden = await TestWorkflows.CreateChainAsync(admin);
        var execution = (await TestWorkflows.RunAsync(admin, hidden))["id"]!.GetValue<string>();
        await WithClientAsync(admin, async mcp =>
        {
            foreach (var tool in new[] { "get_workflow", "run_workflow", "list_executions" })
                (await ErrorAsync(mcp, tool, ("workflowId", hidden))).Should().Contain("not shared");
            (await ErrorAsync(mcp, "get_execution", ("executionId", execution))).Should().Contain("not shared");
            (await ErrorAsync(mcp, "test_step", ("workflowId", hidden), ("stepId", "start"))).Should().Contain("not shared");
            var code = new JsonObject
            {
                ["name"] = $"Code {Guid.NewGuid():N}",
                ["edges"] = new JsonArray(),
                ["nodes"] = new JsonArray(Node("start", "manual"), Node("run", "code", new() { ["Code"] = "return items" }))
            };
            (await ErrorAsync(mcp, "create_workflow_draft", ("draft", code))).Should().Contain("administrator");
        });
    }

    [Fact]
    public async Task ClientBuildsCodeStepsOnlyWhileAnAdministratorAllowsThem()
    {
        using var admin = await factory.CreateAdminClientAsync();
        await WithClientAsync(admin, async mcp =>
        {
            var settings = (await admin.GetFromJsonAsync<McpSettings>("/api/admin/mcp", _ct))!;
            (await admin.PutAsJsonAsync("/api/admin/mcp", settings with { AllowCode = true }, _ct)).EnsureSuccessStatusCode();
            var draft = new JsonObject
            {
                ["name"] = $"Code {Guid.NewGuid():N}",
                ["edges"] = new JsonArray(Edge("start", "run")),
                ["nodes"] = new JsonArray(Node("start", "manual"), Node("run", "code", new() { ["Code"] = "return { id: 1 }" }))
            };
            var id = (await CallAsync(mcp, "create_workflow_draft", ("draft", draft)))["id"]!.GetValue<string>();
            (await CallAsync(mcp, "test_step", ("workflowId", id), ("stepId", "run"))).ToJsonString().Should().Contain("\"id\":1");
            var file = new JsonObject
            {
                ["name"] = $"File {Guid.NewGuid():N}",
                ["edges"] = new JsonArray(),
                ["nodes"] = new JsonArray(Node("start", "manual"), Node("read", "fetch", new() { ["From"] = "Local", ["Path"] = "/etc" }))
            };
            (await ErrorAsync(mcp, "create_workflow_draft", ("draft", file))).Should().Contain("SSH steps and local file paths");

            settings = (await admin.GetFromJsonAsync<McpSettings>("/api/admin/mcp", _ct))!;
            (await admin.PutAsJsonAsync("/api/admin/mcp", settings with { AllowCode = false }, _ct)).EnsureSuccessStatusCode();
            var stored = (await CallAsync(mcp, "get_workflow", ("workflowId", id))).AsObject();
            stored["nodes"]![1]!["config"]!["Code"] = "return []";
            (await ErrorAsync(mcp, "update_workflow", ("workflowId", id), ("draft", stored))).Should().Contain("administrator");
            (await admin.DeleteAsync($"/api/workflows/{id}", _ct)).EnsureSuccessStatusCode();
        });
    }

    // Every example in the bundled skill has to be a workflow Reef accepts
    [Fact]
    public async Task ExamplesInTheBundledSkillAreValidWorkflows()
    {
        using var admin = await factory.CreateAdminClientAsync();
        await WithClientAsync(admin, async mcp =>
        {
            var skill = (await mcp.CallToolAsync("load_skill", new Dictionary<string, object?> { ["name"] = "reef-workflows" }, cancellationToken: _ct)).Content.OfType<TextContentBlock>().Single().Text;
            var examples = JsonBlock().Matches(skill).Select(m => JsonNode.Parse(m.Groups[1].Value)!).Where(n => n["nodes"] is not null).ToList();
            examples.Count.Should().BeGreaterThan(2);
            foreach (var example in examples)
            {
                // Ids in the examples are placeholders, a number passes as a selected id
                foreach (var config in example["nodes"]!.AsArray().Select(n => n!["config"]).OfType<JsonObject>())
                    foreach (var key in config.Where(c => c.Value?.ToString().StartsWith("<") == true).Select(c => c.Key).ToList())
                        config[key] = 1;
                var result = await CallAsync(mcp, "validate_workflow", ("draft", example));
                result["valid"]!.GetValue<bool>().Should().BeTrue($"{example["name"]}: {result["errors"]?.ToJsonString()}");
            }
        });
    }

    [Fact]
    public async Task ReadOnlyKeyCannotRunOrChangeWorkflows()
    {
        using var admin = await factory.CreateAdminClientAsync();
        await WithClientAsync(admin, async mcp =>
        {
            await CallAsync(mcp, "list_workflows");
            (await ErrorAsync(mcp, "run_workflow")).Should().Contain("Run workflows is turned off");
            foreach (var tool in ChangeTools)
                (await ErrorAsync(mcp, tool)).Should().Contain("Change workflows is turned off");
        }, """{"mcp":true}""");
    }

    [Fact]
    public async Task AdminChangesTheAccessOfAnExistingClient()
    {
        using var admin = await factory.CreateAdminClientAsync();
        await WithClientAsync(admin, async mcp =>
        {
            var clients = (await admin.GetFromJsonAsync<JsonArray>("/api/admin/mcp/clients", _ct))!;
            var client = clients.Last(c => c!["name"]!.GetValue<string>() == _keyName)!;
            async Task SetAsync(bool canRun, bool canChange) =>
                (await admin.PutAsJsonAsync($"/api/admin/mcp/clients/{client["id"]}", new { canRun, canChange }, _ct)).EnsureSuccessStatusCode();

            await SetAsync(true, false);
            (await ErrorAsync(mcp, "run_workflow", ("workflowId", "missing"))).Should().Contain("not shared");
            foreach (var tool in ChangeTools)
                (await ErrorAsync(mcp, tool)).Should().Contain("turned off");

            await SetAsync(false, true);
            (await ErrorAsync(mcp, "run_workflow", ("workflowId", "missing"))).Should().Contain("turned off");
            (await ErrorAsync(mcp, "test_step", ("workflowId", "missing"), ("stepId", "start"))).Should().Contain("not shared");
        });
    }

    [Fact]
    public async Task ApiKeyWithoutMcpAccessCannotBecomeAClient()
    {
        using var admin = await factory.CreateAdminClientAsync();
        var key = (await (await admin.PostAsJsonAsync("/api/admin/api-keys", new { name = $"Api {Guid.NewGuid():N}", permissions = """{"write":true}""" }, _ct)).Content.ReadFromJsonAsync<JsonObject>(_ct))!;
        (await admin.PutAsJsonAsync($"/api/admin/mcp/clients/{key["id"]}", new { canRun = true, canChange = true }, _ct)).StatusCode.Should().Be(System.Net.HttpStatusCode.NotFound);
        (await admin.DeleteAsync($"/api/admin/api-keys/{key["id"]}", _ct)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task StepTestRefusesQueriesAndRequestsThatCanChangeData()
    {
        using var admin = await factory.CreateAdminClientAsync();
        var connection = await CreateConnectionAsync(admin);
        var template = await EmailProfiles.IdOfAsync(await admin.PostAsJsonAsync("/api/templates",
            new { name = $"Guarded {Guid.NewGuid():N}", type = "ScribanTemplate", outputFormat = "JSON", template = "{}" }, _ct));
        await WithClientAsync(admin, async mcp =>
        {
            var draft = new JsonObject
            {
                ["name"] = $"Guarded {Guid.NewGuid():N}",
                ["nodes"] = new JsonArray(Node("start", "manual"),
                    Node("rows", "query", new() { ["ConnectionId"] = connection, ["Query"] = "SELECT 1; DELETE FROM orders" }),
                    Node("page", "template", new() { ["TemplateId"] = template }),
                    Node("send", "fetch", new() { ["From"] = "Http", ["Method"] = "POST", ["Settings"] = new JsonObject { ["url"] = "https://example.invalid" } })),
                ["edges"] = new JsonArray(Edge("start", "rows"), Edge("rows", "page"), Edge("page", "send"))
            };
            var id = (await CallAsync(mcp, "create_workflow_draft", ("draft", draft)))["id"]!.GetValue<string>();
            foreach (var step in new[] { "rows", "page" })
                (await ErrorAsync(mcp, "test_step", ("workflowId", id), ("stepId", step))).Should().Contain("single SELECT");
            (await ErrorAsync(mcp, "test_step", ("workflowId", id), ("stepId", "send"))).Should().Contain("GET and HEAD");
            (await admin.DeleteAsync($"/api/workflows/{id}", _ct)).EnsureSuccessStatusCode();
        });
    }

    [Theory]
    [InlineData("""{"write":true,"mcp":true}""", System.Net.HttpStatusCode.OK)]
    [InlineData(ApiKeyAuthenticationHandler.McpPermissions, System.Net.HttpStatusCode.Unauthorized)]
    public async Task KeyReachesTheApiOnlyWithApiWriteAccess(string permissions, System.Net.HttpStatusCode api)
    {
        using var admin = await factory.CreateAdminClientAsync();
        await WithClientAsync(admin, async mcp => (await ErrorAsync(mcp, "run_workflow", ("workflowId", "missing"))).Should().Contain("not shared"), permissions, async key =>
        {
            using var client = factory.CreateClient();
            client.DefaultRequestHeaders.Add(ApiKeyAuthenticationHandler.Header, key);
            (await client.GetAsync("/api/workflows", _ct)).StatusCode.Should().Be(api);
        });
    }

    private async Task<string> CreateConnectionAsync(HttpClient admin) => await EmailProfiles.IdOfAsync(await admin.PostAsJsonAsync("/api/connections",
        new { name = $"Mcp {Guid.NewGuid():N}", type = "Sqlite", connectionString = $"Data Source={Path.Combine(factory.DataFolder, $"mcp-{Guid.NewGuid():N}.db")};Password=", isActive = true, hash = "" }, _ct));

    private async Task WithClientAsync(HttpClient admin, Func<McpClient, Task> act, string permissions = ApiKeyAuthenticationHandler.McpPermissions, Func<string, Task>? withKey = null)
    {
        var initial = (await admin.GetFromJsonAsync<McpSettings>("/api/admin/mcp", _ct))!;
        (await admin.PutAsJsonAsync("/api/admin/mcp", initial with { Enabled = true, AllowDrafts = true, ShareNewWorkflows = false }, _ct)).EnsureSuccessStatusCode();
        var key = (await (await admin.PostAsJsonAsync("/api/admin/api-keys", new { name = _keyName, permissions }, _ct)).Content.ReadFromJsonAsync<JsonObject>(_ct))!;
        try
        {
            using var client = factory.CreateClient();
            client.DefaultRequestHeaders.Authorization = new("Bearer", key["apiKey"]!.GetValue<string>());
            await using var mcp = await McpClient.CreateAsync(new HttpClientTransport(new() { Endpoint = new Uri(client.BaseAddress!, "mcp"), TransportMode = HttpTransportMode.StreamableHttp }, client), cancellationToken: _ct);
            await act(mcp);
            if (withKey is not null)
                await withKey(key["apiKey"]!.GetValue<string>());
        }
        finally
        {
            var current = (await admin.GetFromJsonAsync<McpSettings>("/api/admin/mcp", _ct))!;
            (await admin.PutAsJsonAsync("/api/admin/mcp", initial with { Revision = current.Revision }, _ct)).EnsureSuccessStatusCode();
            await admin.DeleteAsync($"/api/admin/api-keys/{key["id"]}", _ct);
        }
    }

    private static JsonObject Edge(string from, string to) => new() { ["from"] = from, ["to"] = to };

    private static JsonObject Node(string id, string type, JsonObject? config = null) => new() { ["id"] = id, ["type"] = type, ["config"] = config ?? new JsonObject() };

    private async Task<JsonNode> CallAsync(McpClient mcp, string tool, params (string Key, object Value)[] args)
    {
        var result = await mcp.CallToolAsync(tool, args.ToDictionary(a => a.Key, a => (object?)a.Value), cancellationToken: _ct);
        var text = result.Content.OfType<TextContentBlock>().Single().Text;
        result.IsError.Should().NotBe(true, $"{tool}: {text}");
        return JsonNode.Parse(text)!;
    }

    private async Task<string> ErrorAsync(McpClient mcp, string tool, params (string Key, object Value)[] args)
    {
        var result = await mcp.CallToolAsync(tool, args.ToDictionary(a => a.Key, a => (object?)a.Value), cancellationToken: _ct);
        result.IsError.Should().BeTrue(tool);
        return result.Content.OfType<TextContentBlock>().Single().Text;
    }

    [GeneratedRegex("```json\n(.+?)\n```", RegexOptions.Singleline)]
    private static partial Regex JsonBlock();
}
