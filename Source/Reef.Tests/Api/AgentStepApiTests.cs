using System.Collections.Concurrent;
using System.Net;
using System.Text.Json.Nodes;
using FluentAssertions;
using Reef.Core.Agents;
using Reef.Tests.Templates;
using static Reef.Tests.Api.TestWorkflows;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public sealed class AgentStepApiTests(ReefApiFactory factory) : IDisposable
{
    private const string Key = "sk-test-0123456789";
    private readonly MockHttpServer _model = new();
    private readonly ConcurrentQueue<JsonNode> _replies = new();
    private readonly ConcurrentQueue<(string Path, string? Authorization)> _calls = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    public void Dispose() => _model.Dispose();

    [Fact(DisplayName = "An agent calls a connected step and answers with its result")]
    public async Task CallsConnectedStep()
    {
        Reply(OpenAi(("lookup", """{"city":"Oslo"}""")), OpenAi("It is 4 degrees"));

        var run = await RunAsync(Agent(new() { ["Prompt"] = "Weather in Oslo?", ["Instructions"] = "Be short", ["IncludeSteps"] = true }),
            [Tool("lookup", "code", new() { ["Code"] = "return { city: $json.city, degrees: 4 }" }, "Returns the temperature of a city")]);

        Status(run).Should().Be("Success", run.ToJsonString());
        var row = Rows(run, "agent").Single()!;
        row["output"]!.GetValue<string>().Should().Be("It is 4 degrees");
        row["steps"]![0]!.ToJsonString().Should().Contain("lookup").And.Contain("Oslo").And.Contain("degrees");
        Rows(run, "lookup").Single()!.ToJsonString().Should().Be("""{"city":"Oslo","degrees":4}""");
        NodeRun(run, "lookup")!["status"]!.GetValue<string>().Should().Be("Success");
        _model.LastRequestBody.Should().Contain("degrees").And.Contain("Be short").And.Contain("Returns the temperature of a city");
        _calls.Should().OnlyContain(c => c.Path == "/v1/chat/completions" && c.Authorization == $"Bearer {Key}");
    }

    [Fact(DisplayName = "An Anthropic agent sends the reasoning back with the tool result")]
    public async Task AnthropicKeepsReasoning()
    {
        Reply(
            Anthropic("tool_use",
                new JsonObject { ["type"] = "thinking", ["thinking"] = "", ["signature"] = "signed-reasoning" },
                new JsonObject { ["type"] = "tool_use", ["id"] = "call_1", ["name"] = "lookup", ["input"] = new JsonObject { ["city"] = "Oslo" }, ["caller"] = new JsonObject { ["type"] = "direct" } }),
            Anthropic("end_turn", new JsonObject { ["type"] = "text", ["text"] = "4 degrees" }));

        var run = await RunAsync(Agent(new() { ["Prompt"] = "Weather?", ["Provider"] = "Anthropic" }),
            [Tool("lookup", "code", new() { ["Code"] = "return { city: $json.city, degrees: 4 }" })]);

        Rows(run, "agent").Single()!["output"]!.GetValue<string>().Should().Be("4 degrees");
        _model.LastRequestBody.Should().Contain("signed-reasoning").And.Contain("tool_result").And.Contain("degrees");
        _calls.Should().OnlyContain(c => c.Path == "/v1/messages" && c.Authorization == $"Bearer {Key}");
    }

    [Fact(DisplayName = "An agent runs once per row and later steps read the source row")]
    public async Task RunsPerRow()
    {
        Reply(OpenAi("first"), OpenAi("second"));

        var run = await RunAsync(Agent(new() { ["Prompt"] = "About {{ json.id }}", ["RunPerRow"] = true }), [],
            before: Node("rows", "code", new() { ["Code"] = "return [{ id: 1 }, { id: 2 }]" }),
            after: Node("read", "set", new() { ["Fields"] = new JsonArray(new JsonObject { ["name"] = "id", ["value"] = "{{ node.rows.item.id }}" }) }));

        Rows(run, "read").Select(r => $"{r!["output"]} {r["id"]}").Should().Equal("first 1", "second 2");
        _model.LastRequestBody.Should().Contain("About 2");
    }

    private static JsonArray Columns(params (string Name, string Type)[] columns) =>
        [.. columns.Select(c => (JsonNode)new JsonObject { ["name"] = c.Name, ["type"] = c.Type, ["description"] = $"The {c.Name}" })];

    [Fact(DisplayName = "An answer with output columns becomes a typed row")]
    public async Task AnswerColumnsBecomeRow()
    {
        Reply(OpenAi("```json\n{\"city\":\"Oslo\",\"degrees\":4,\"price\":1.5,\"rain\":true,\"note\":null}\n```"));
        var run = await RunAsync(Agent(new() { ["Prompt"] = "Go", [AnswerColumns.Key] = Columns(("city", ""), ("degrees", "int"), ("price", "decimal"), ("rain", "bool"), ("note", "")) }), []);
        Rows(run, "agent").Single()!.ToJsonString().Should().Be("""{"city":"Oslo","degrees":4,"price":1.5,"rain":true,"note":null}""");
        var format = JsonNode.Parse(_model.LastRequestBody!)!["response_format"]!;
        format["type"]!.GetValue<string>().Should().Be("json_schema");
        format["json_schema"]!["schema"]!["properties"]!["degrees"]!["description"]!.GetValue<string>().Should().Be("The degrees");
    }

    [Theory(DisplayName = "The model receives the error of an answer that does not match the output columns")]
    [InlineData("four", "not a JSON object")]
    [InlineData("""{"city":"Oslo"}""", "degrees is missing")]
    [InlineData("""{"degrees":"four"}""", "not of type integer")]
    public async Task InvalidAnswerIsRepeated(string answer, string error)
    {
        Reply(OpenAi(answer), OpenAi("""{"degrees":4}"""));
        var run = await RunAsync(Agent(new() { ["Prompt"] = "Go", [AnswerColumns.Key] = Columns(("degrees", "int")) }), []);
        Rows(run, "agent").Single()!["degrees"]!.GetValue<int>().Should().Be(4);
        _model.LastRequestBody.Should().Contain(error);
    }

    [Fact(DisplayName = "An Anthropic reply that breaks the schema runs no tool and is requested again")]
    public async Task AnthropicSchemaFailureIsRepeated()
    {
        Reply(
            Anthropic("schema_enforcement_failed", new JsonObject { ["type"] = "tool_use", ["id"] = "call_1", ["name"] = "lookup", ["input"] = new JsonObject(), ["caller"] = new JsonObject { ["type"] = "direct" } }),
            Anthropic("end_turn", new JsonObject { ["type"] = "text", ["text"] = """{"degrees":4}""" }));
        var run = await RunAsync(Agent(new() { ["Prompt"] = "Go", ["Provider"] = "Anthropic", [AnswerColumns.Key] = Columns(("degrees", "int")) }),
            [Tool("lookup", "code", new() { ["Code"] = "return { a: 1 }" })]);
        Rows(run, "agent").Single()!["degrees"]!.GetValue<int>().Should().Be(4);
        NodeRun(run, "lookup")!["status"]!.GetValue<string>().Should().Be("Skipped");
        JsonNode.Parse(_model.LastRequestBody!)!["output_config"]!["format"]!["type"]!.GetValue<string>().Should().Be("json_schema");
    }

    [Fact(DisplayName = "Output columns with the same name are invalid")]
    public async Task RepeatedColumnIsInvalid()
    {
        var client = await factory.CreateAdminClientAsync();
        var agent = Agent(new() { ["Prompt"] = "Go", ["SecretId"] = await SecretAsync(client), [AnswerColumns.Key] = Columns(("a", ""), ("A", "int")) });
        var created = await client.PostAsJsonAsync("/api/workflows", Document(agent, []), _ct);
        created.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await created.Content.ReadAsStringAsync(_ct)).Should().Contain("Output columns contains a twice");
    }

    [Fact(DisplayName = "The answer keeps the source row, the files and the declared column types")]
    public async Task AnswerKeepsRowContract()
    {
        _model.Handle = (request, _) => request.Url!.AbsolutePath == "/orders.csv" ? "id\n7" : OpenAi("""{"price":null}""").ToJsonString();
        _model.ContentType = "application/json";
        var agent = Agent(new() { ["Prompt"] = "Go", [AnswerColumns.Key] = Columns(("price", "decimal")) });
        var run = await RunAsync(agent, [],
            before: Node("rows", "fetch", new() { ["From"] = "Http", ["Response"] = "File", ["Settings"] = new JsonObject { ["url"] = _model.BaseUrl + "orders.csv" } }),
            after: Node("read", "parse", new() { ["Format"] = "CSV" }));
        Status(run).Should().Be("Success", run.ToJsonString());
        Rows(run, "read").Single()!["id"]!.ToString().Should().Be("7");
        NodeRun(run, "agent")!.ToJsonString().Should().Contain("decimal");

        var traced = await RunAsync(Agent(new() { ["Prompt"] = "Go", [AnswerColumns.Key] = Columns(("price", "decimal")) }), [],
            before: Node("rows", "code", new() { ["Code"] = "return [{ id: 7 }]" }),
            after: Node("read", "set", new() { ["Fields"] = new JsonArray(new JsonObject { ["name"] = "id", ["value"] = "{{ node.rows.item.id }}" }) }));
        Rows(traced, "read").Single()!["id"]!.ToString().Should().Be("7");
    }

    [Fact(DisplayName = "Tools with the same name all run")]
    public async Task SameToolNames()
    {
        Reply(OpenAi(("lookup", "{}")), OpenAi(("lookup_2", "{}")), OpenAi("Done"));
        JsonObject Named(string id) { var tool = Tool(id, "code", new() { ["Code"] = "return { a: 1 }" }); tool["name"] = "lookup"; return tool; }
        var run = await RunAsync(Agent(new() { ["Prompt"] = "Go" }), [Named("a"), Named("lookup")]);
        NodeRun(run, "a")!["status"]!.GetValue<string>().Should().Be("Success");
        NodeRun(run, "lookup")!["status"]!.GetValue<string>().Should().Be("Success");
    }

    [Theory(DisplayName = "A tool input with a repeated name does not fail the agent step")]
    [InlineData("""{"city":"a","city":"b"}""")]
    [InlineData("""{"city":{"x":1,"x":2}}""")]
    public async Task RepeatedInputName(string input)
    {
        Reply(OpenAi(("lookup", input)), OpenAi("Done"));
        var run = await RunAsync(Agent(new() { ["Prompt"] = "Go" }), [Tool("lookup", "code", new() { ["Code"] = "return { a: 1 }" })]);
        Rows(run, "agent").Single()!["output"]!.GetValue<string>().Should().Be("Done");
    }

    [Fact(DisplayName = "An agent does not call a link-local address")]
    public async Task LinkLocalIsBlocked()
    {
        var client = await factory.CreateAdminClientAsync();
        var secret = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/secrets",
            new { name = $"Local {Guid.NewGuid():N}", type = "Bearer", value = "x", host = "http://169.254.169.254" }, _ct));
        var agent = Agent(new() { ["Prompt"] = "Go", ["SecretId"] = secret });
        var run = await TestWorkflows.RunAsync(client, await CreateChainAsync(client, agent));
        run["errorMessage"]!.GetValue<string>().Should().Contain("link-local addresses");
    }

    [Theory(DisplayName = "Agent limits outside their range are invalid")]
    [InlineData("MaxIterations", 101, "Maximum iterations must be between 1 and 100")]
    [InlineData("MaxIterations", 0, "Maximum iterations must be between 1 and 100")]
    [InlineData("TimeoutSeconds", 901, "Timeout in seconds must be between 1 and 900")]
    public async Task LimitsHaveRange(string key, int value, string message)
    {
        var client = await factory.CreateAdminClientAsync();
        var agent = Agent(new() { ["Prompt"] = "Go", ["SecretId"] = await SecretAsync(client), [key] = value });
        var created = await client.PostAsJsonAsync("/api/workflows", Document(agent, []), _ct);
        created.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await created.Content.ReadAsStringAsync(_ct)).Should().Contain(message);
    }

    [Fact(DisplayName = "A failed tool returns its error to the model and the run has a warning")]
    public async Task FailedToolIsReported()
    {
        Reply(OpenAi(("lookup", "{}")), OpenAi("No data"));

        var run = await RunAsync(Agent(new() { ["Prompt"] = "Go" }), [Tool("lookup", "code", new() { ["Code"] = "throw new Error('no stock')" })]);

        Rows(run, "agent").Single()!["output"]!.GetValue<string>().Should().Be("No data");
        NodeRun(run, "lookup")!["status"]!.GetValue<string>().Should().Be("Warning");
        run["errorMessage"]!.GetValue<string>().Should().Contain("no stock");
        _model.LastRequestBody.Should().Contain("no stock");
    }

    [Fact(DisplayName = "Tools do not run when the model does not call them")]
    public async Task UnusedToolIsSkipped()
    {
        Reply(OpenAi("Hello"));
        var run = await RunAsync(Agent(new() { ["Prompt"] = "Hi" }), [Tool("lookup", "code", new() { ["Code"] = "return { a: 1 }" })]);
        NodeRun(run, "lookup")!["status"]!.GetValue<string>().Should().Be("Skipped");
    }

    [Fact(DisplayName = "Tools do not run when the agent is skipped or fails with an error output")]
    public async Task ToolsNeverRunAsBranch()
    {
        var skipped = await RunAsync(Agent(new() { ["Prompt"] = "Hi", ["SkipWhenEmpty"] = true }), [Tool("lookup", "code", new() { ["Code"] = "return { a: 1 }" })]);
        NodeRun(skipped, "lookup")!["status"]!.GetValue<string>().Should().Be("Skipped");

        _model.SetResponse(400, """{"error":{"message":"bad"}}""");
        var failed = await RunAsync(Agent(new() { ["Prompt"] = "Hi", ["OnError"] = "ErrorOutput" }), [Tool("lookup", "code", new() { ["Code"] = "return { a: 1 }" })]);
        NodeRun(failed, "lookup")!["status"]!.GetValue<string>().Should().Be("Skipped");
    }

    [Fact(DisplayName = "An agent without an answer stops at the maximum iterations")]
    public async Task StopsAtMaximumIterations()
    {
        Reply([.. Enumerable.Range(0, 5).Select(_ => OpenAi(("lookup", "{}")))]);
        var run = await RunAsync(Agent(new() { ["Prompt"] = "Go", ["MaxIterations"] = 2 }), [Tool("lookup", "code", new() { ["Code"] = "return { a: 1 }" })]);
        Status(run).Should().Be("Failed");
        run["errorMessage"]!.GetValue<string>().Should().Contain("No answer after 2 iterations");
        _calls.Should().HaveCount(2);
    }

    [Fact(DisplayName = "A cut-off reply fails and runs no tool")]
    public async Task CutOffReplyFails()
    {
        var reply = OpenAi(("lookup", "{}"));
        reply["choices"]![0]!["finish_reason"] = "length";
        Reply(reply);
        var run = await RunAsync(Agent(new() { ["Prompt"] = "Go" }), [Tool("lookup", "code", new() { ["Code"] = "return { a: 1 }" })]);
        Status(run).Should().Be("Failed", run.ToJsonString());
        run["errorMessage"]!.GetValue<string>().Should().Contain("output limit");
        NodeRun(run, "lookup").Should().BeNull();
    }

    [Theory(DisplayName = "An Anthropic reply that is refused or cut off fails and runs no tool")]
    [InlineData("refusal", "refused")]
    [InlineData("max_tokens", "output limit")]
    public async Task AnthropicStopReasonFails(string stop, string message)
    {
        Reply(Anthropic(stop, new JsonObject { ["type"] = "tool_use", ["id"] = "call_1", ["name"] = "lookup", ["input"] = new JsonObject(), ["caller"] = new JsonObject { ["type"] = "direct" } }));
        var run = await RunAsync(Agent(new() { ["Prompt"] = "Go", ["Provider"] = "Anthropic" }), [Tool("lookup", "code", new() { ["Code"] = "return { a: 1 }" })]);
        run["errorMessage"]!.GetValue<string>().Should().Contain(message);
        NodeRun(run, "lookup").Should().BeNull();
    }

    [Fact(DisplayName = "A provider error does not contain the key")]
    public async Task ErrorHidesKey()
    {
        _model.SetResponse(401, $$$"""{"error":{"message":"Invalid key {{{Key}}}","type":"invalid_request_error"}}""");
        var run = await RunAsync(Agent(new() { ["Prompt"] = "Go" }), []);
        Status(run).Should().Be("Failed");
        run["errorMessage"]!.GetValue<string>().Should().Contain("Invalid key").And.NotContain(Key);
    }

    [Fact(DisplayName = "A redirect does not send the key to another host")]
    public async Task RedirectIsNotFollowed()
    {
        using var other = new MockHttpServer();
        _model.Handle = (_, response) => { response.StatusCode = 307; response.RedirectLocation = other.BaseUrl; return ""; };
        var run = await RunAsync(Agent(new() { ["Prompt"] = "Go" }), []);
        Status(run).Should().Be("Failed");
        other.RequestCount.Should().Be(0);
    }

    [Fact(DisplayName = "A step test refuses an agent with a tool that sends or changes data")]
    public async Task TestRefusesChangingTool()
    {
        var client = await factory.CreateAdminClientAsync();
        var id = await CreateAsync(client, Agent(new() { ["Prompt"] = "Go" }),
            [Tool("update", "fetch", new() { ["From"] = "Http", ["Method"] = "DELETE", ["Settings"] = new JsonObject { ["url"] = _model.BaseUrl } })]);
        var test = await client.PostAsJsonAsync($"/api/workflows/{id}/nodes/agent/test", new JsonArray(), _ct);
        test.IsSuccessStatusCode.Should().BeFalse();
        (await test.Content.ReadAsStringAsync(_ct)).Should().Contain("runs only in a full run");
        _calls.Should().BeEmpty();
    }

    [Theory(DisplayName = "Steps that cannot be a tool are invalid")]
    [InlineData("sort", """{"Columns":[{"column":"a"}]}""", false, "Send email or Send to queue")]
    [InlineData("code", """{"Code":"return items"}""", true, "is a tool and cannot have a next step")]
    public async Task InvalidTools(string type, string config, bool next, string message)
    {
        var client = await factory.CreateAdminClientAsync();
        var body = Document(Agent(new() { ["Prompt"] = "Go" }), [Tool("tool", type, JsonNode.Parse(config)!.AsObject())]);
        body["nodes"]![1]!["config"]!["SecretId"] = await SecretAsync(client);
        if (next)
        {
            body["nodes"]!.AsArray().Add(Node("after", "code", new() { ["Code"] = "return items" }));
            body["edges"]!.AsArray().Add(Edge("tool", "after"));
        }
        var created = await client.PostAsJsonAsync("/api/workflows", body, _ct);
        created.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await created.Content.ReadAsStringAsync(_ct)).Should().Contain(message);
    }

    [Fact(DisplayName = "A saved secret lists the models of its provider")]
    public async Task SecretListsModels()
    {
        _model.Respond = uri => uri.AbsolutePath == "/api/v1/models" ? """{"object":"list","data":[{"id":"small","object":"model","created":1,"owned_by":"me"}]}""" : "{}";
        var client = await factory.CreateAdminClientAsync();
        var models = await client.GetFromJsonAsync<string[]>($"/api/secrets/{await SecretAsync(client)}/models?path=/api/v1", _ct);
        models.Should().Equal("small");
    }

    [Theory]
    [InlineData("https://api.anthropic.com", true, true, "")]
    [InlineData("https://api.openai.com", true, false, "/v1")]
    [InlineData("https://openrouter.ai", true, false, "/api/v1")]
    [InlineData("https://api.venice.ai", true, false, "/api/v1")]
    [InlineData("http://ollama:11434", true, false, "/v1")]
    [InlineData("https://shop.example.com", false, false, "/v1")]
    public void Find_Host_ReturnsProvider(string host, bool known, bool anthropic, string path)
    {
        var provider = ModelProviders.Find(host);
        (provider.Known, provider.Anthropic, provider.Path).Should().Be((known, anthropic, path));
    }

    private void Reply(params JsonNode[] replies)
    {
        foreach (var reply in replies)
            _replies.Enqueue(reply);
        _model.ContentType = "application/json";
        _model.Handle = (request, _) =>
        {
            _calls.Enqueue((request.Url!.AbsolutePath, request.Headers["Authorization"]));
            return _replies.TryDequeue(out var reply) ? reply.ToJsonString() : "{}";
        };
    }

    private static JsonNode OpenAi(string text) => OpenAi(new JsonObject { ["role"] = "assistant", ["content"] = text }, "stop");

    private static JsonNode OpenAi((string Name, string Arguments) call) => OpenAi(new JsonObject
    {
        ["role"] = "assistant",
        ["content"] = null,
        ["tool_calls"] = new JsonArray(new JsonObject
        {
            ["id"] = $"call_{Guid.NewGuid():N}", ["type"] = "function", ["function"] = new JsonObject { ["name"] = call.Name, ["arguments"] = call.Arguments }
        })
    }, "tool_calls");

    private static JsonNode OpenAi(JsonObject message, string finish) => new JsonObject
    {
        ["id"] = "chat", ["object"] = "chat.completion", ["created"] = 1, ["model"] = "small",
        ["choices"] = new JsonArray(new JsonObject { ["index"] = 0, ["message"] = message, ["finish_reason"] = finish }),
        ["usage"] = new JsonObject { ["prompt_tokens"] = 10, ["completion_tokens"] = 5, ["total_tokens"] = 15 }
    };

    private static JsonNode Anthropic(string stop, params JsonNode[] content) => new JsonObject
    {
        ["id"] = "msg_1", ["type"] = "message", ["role"] = "assistant", ["model"] = "small", ["content"] = new JsonArray(content), ["stop_reason"] = stop, ["stop_sequence"] = null,
        ["usage"] = new JsonObject { ["input_tokens"] = 10, ["output_tokens"] = 5 }
    };

    private static JsonObject Agent(JsonObject config)
    {
        config["Model"] = "small";
        return Node("agent", "agent", config);
    }

    private static JsonObject Tool(string id, string type, JsonObject config, string? note = null)
    {
        var node = Node(id, type, config);
        node["note"] = note;
        return node;
    }

    private async Task<string> SecretAsync(HttpClient client)
    {
        var created = await client.PostAsJsonAsync("/api/secrets", new { name = $"Model {Guid.NewGuid():N}", type = "Bearer", value = Key, host = _model.BaseUrl }, _ct);
        created.EnsureSuccessStatusCode();
        return (await created.Content.ReadFromJsonAsync<JsonObject>(_ct))!["id"]!.GetValue<string>();
    }

    private static JsonObject Document(JsonObject agent, JsonObject[] tools, JsonObject? before = null, JsonObject? after = null)
    {
        var nodes = new JsonArray(Node("start", "manual"), agent);
        var edges = new JsonArray(Edge(before is null ? "start" : "rows", "agent"));
        if (before is not null)
        {
            nodes.Add(before);
            edges.Add(Edge("start", "rows"));
        }
        if (after is not null)
        {
            nodes.Add(after);
            edges.Add(Edge("agent", "read"));
        }
        foreach (var tool in tools)
        {
            nodes.Add(tool);
            edges.Add(Edge("agent", tool["id"]!.GetValue<string>(), "tools"));
        }
        return new() { ["name"] = $"Agent {Guid.NewGuid():N}", ["nodes"] = nodes, ["edges"] = edges };
    }

    private async Task<string> CreateAsync(HttpClient client, JsonObject agent, JsonObject[] tools, JsonObject? before = null, JsonObject? after = null)
    {
        agent["config"]!["SecretId"] = await SecretAsync(client);
        var created = await client.PostAsJsonAsync("/api/workflows", Document(agent, tools, before, after), _ct);
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(_ct));
        return (await created.Content.ReadFromJsonAsync<JsonObject>(_ct))!["id"]!.GetValue<string>();
    }

    private async Task<JsonObject> RunAsync(JsonObject agent, JsonObject[] tools, JsonObject? before = null, JsonObject? after = null)
    {
        var client = await factory.CreateAdminClientAsync();
        return await TestWorkflows.RunAsync(client, await CreateAsync(client, agent, tools, before, after));
    }

    private static string Status(JsonObject run) => run["status"]!.GetValue<string>();

    private static JsonArray Rows(JsonObject run, string node) =>
        JsonNode.Parse(NodeRun(run, node)!["outputSampleJson"]?.GetValue<string>() ?? throw new InvalidOperationException(run.ToJsonString()))!["main"]!["items"]!.AsArray();
}
