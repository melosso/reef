using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using FluentAssertions;
using Reef.Tests.Helpers;
using Reef.Tests.Templates;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class ContactCleanupWorkflowTests(ReefApiFactory factory)
{
    private const string Excel = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private static JsonObject Fetch(string id, string method, string url, JsonObject? extra = null)
    {
        var config = extra ?? new JsonObject();
        config["From"] = "Http";
        config["Method"] = method;
        config["RunPerRow"] = true;
        config["Settings"] = new JsonObject { ["url"] = url, ["authType"] = "Bearer", ["authToken"] = "demo-token" };
        return TestWorkflows.Node(id, "fetch", config);
    }

    private async Task<(string Id, string Url)> CreateAsync(HttpClient client, string api)
    {
        var created = await client.PostAsJsonAsync("/api/workflows", new JsonObject
        {
            ["name"] = $"Contacts {Guid.NewGuid():N}",
            ["active"] = true,
            ["nodes"] = new JsonArray(
                TestWorkflows.Node("hook", "webhook"),
                TestWorkflows.Node("rows", "parse", new JsonObject { ["Format"] = "XLSX" }),
                TestWorkflows.Node("filled", "if", new JsonObject { ["Column"] = "emails", ["Operator"] = "isNotEmpty" }),
                Fetch("search", "POST", api + "search", new JsonObject
                {
                    ["RecordsPath"] = "results",
                    ["OnError"] = "ErrorOutput",
                    ["Body"] = """{"limit":1,"filterGroups":[{"filters":[{"propertyName":"email","operator":"EQ","value":{{ json.emails | object.to_json }}}]}]}"""
                }),
                TestWorkflows.Node("found", "if", new JsonObject { ["Column"] = "id", ["Operator"] = "isNotEmpty" }),
                Fetch("delete", "DELETE", api + "contacts/{{ json.id }}")),
            ["edges"] = new JsonArray(
                TestWorkflows.Edge("hook", "rows"),
                TestWorkflows.Edge("rows", "filled"),
                TestWorkflows.Edge("filled", "search", "true"),
                TestWorkflows.Edge("search", "found"),
                TestWorkflows.Edge("found", "delete", "true"))
        }, _ct);
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(_ct));
        var id = (await created.Content.ReadFromJsonAsync<JsonObject>(_ct))!["id"]!.GetValue<string>();
        var token = await client.PostAsync($"/api/workflows/{id}/webhooks/hook/token", null, _ct);
        return (id, (await token.Content.ReadFromJsonAsync<JsonObject>(_ct))!["url"]!.GetValue<string>());
    }

    private async Task<JsonObject> FinishedAsync(HttpClient client, HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.Accepted, await response.Content.ReadAsStringAsync(_ct));
        var id = (await response.Content.ReadFromJsonAsync<JsonObject>(_ct))!["executionId"]!.GetValue<string>();
        for (var i = 0; i < 150; i++)
        {
            var run = (await client.GetFromJsonAsync<JsonObject>($"/api/workflow-executions/{id}", _ct))!;
            if (run["status"]!.GetValue<string>() != "Running")
                return run;
            await Task.Delay(100, _ct);
        }
        throw new TimeoutException("The run did not finish");
    }

    private static HttpContent File(byte[] bytes, bool form)
    {
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(Excel);
        return form ? new MultipartFormDataContent { { file, "data", "../contacts.xlsx" } } : file;
    }

    [Theory(DisplayName = "Uploaded Excel file deletes only the contacts the API finds")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UploadDeletesFoundContacts(bool form)
    {
        using var api = new MockHttpServer();
        var searched = new List<string>();
        var deleted = new List<string>();
        api.Handle = (request, response) =>
        {
            request.Headers["Authorization"].Should().Be("Bearer demo-token");
            if (request.HttpMethod == "DELETE")
            {
                deleted.Add(request.Url!.AbsolutePath);
                response.StatusCode = 204;
                return "";
            }
            var email = JsonNode.Parse(api.LastRequestBody!)!["filterGroups"]![0]!["filters"]![0]!["value"]!.GetValue<string>();
            searched.Add(email);
            if (email.StartsWith("broken"))
                response.StatusCode = 400;
            return email.StartsWith("known") ? """{"results":[{"id":"501"}]}""" : """{"results":[]}""";
        };
        var client = await factory.CreateAdminClientAsync();
        var (_, url) = await CreateAsync(client, api.BaseUrl);
        // The sheet has its own id column, a failed search must not delete by it
        var file = ExcelFiles.Create(
            [ExcelFiles.Text("A1", "emails"), ExcelFiles.Text("B1", "id")],
            [ExcelFiles.Text("A2", "known@example.com"), ExcelFiles.Text("B2", "1")],
            [ExcelFiles.Text("B3", "2")],
            [ExcelFiles.Text("A4", "\"odd\"@example.com"), ExcelFiles.Text("B4", "3")],
            [ExcelFiles.Text("A5", "broken@example.com"), ExcelFiles.Text("B5", "4")]);

        var run = await FinishedAsync(client, await factory.CreateClient().PostAsync(url, File(file, form), _ct));

        searched.Should().Equal("known@example.com", "\"odd\"@example.com", "broken@example.com");
        deleted.Should().Equal("/contacts/501");
        run["status"]!.GetValue<string>().Should().NotBe("Failed", run.ToJsonString());
    }

    [Fact]
    public async Task NoMatchDeletesNothing()
    {
        using var api = new MockHttpServer();
        var methods = new List<string>();
        api.Handle = (request, _) =>
        {
            methods.Add(request.HttpMethod);
            return """{"results":[]}""";
        };
        var client = await factory.CreateAdminClientAsync();
        var (_, url) = await CreateAsync(client, api.BaseUrl);

        await FinishedAsync(client, await factory.CreateClient().PostAsync(url, File(ExcelFiles.Create([ExcelFiles.Text("A1", "emails")], [ExcelFiles.Text("A2", "gone@example.com")]), true), _ct));

        methods.Should().Equal("POST");
    }

    [Fact]
    public async Task UploadsNeedAValidTokenAFileAndARoomySize()
    {
        var client = await factory.CreateAdminClientAsync();
        var (_, url) = await CreateAsync(client, "http://127.0.0.1:1/");
        var anonymous = factory.CreateClient();

        (await anonymous.PostAsync("/webhooks/workflows/reef_wh_" + new string('a', 43), File([1], true), _ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await anonymous.PostAsync(url, new MultipartFormDataContent { { new StringContent("x"), "field" } }, _ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await anonymous.PostAsync(url, File(new byte[26 * 1024 * 1024], false), _ct)).StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
    }

    [Theory]
    [InlineData("DELETE")]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    public async Task StepTestRefusesRequestsThatChangeData(string method)
    {
        using var api = new MockHttpServer();
        var client = await factory.CreateAdminClientAsync();
        var id = await TestWorkflows.CreateChainAsync(client, Fetch("change", method, api.BaseUrl));

        var test = await client.PostAsJsonAsync($"/api/workflows/{id}/nodes/change/test", new JsonArray(new JsonObject()), _ct);

        test.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        api.RequestCount.Should().Be(0);
    }
}
