using System.Net;
using System.Text.Json.Nodes;
using FluentAssertions;
using Reef.Core.Workflows;
using Reef.Core.Workflows.Models;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class WorkflowToolTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task UnavailableToolsShareOneCheckAcrossCatalogAndValidation()
    {
        var calls = 0;
        var tool = new WorkflowTool("parse", "Format", "MARKITDOWN", "Unsupported host", _ =>
        {
            calls++;
            throw new PlatformNotSupportedException();
        });
        var tools = new WorkflowTools([tool]);
        var document = new WorkflowDocument
        {
            Nodes =
            [
                new() { Id = "disabled", Type = "parse", Disabled = true, Config = new() { ["Format"] = "MARKITDOWN" } },
                new() { Id = "sheet", Type = "parse", Config = new() { ["Format"] = "ODS" } }
            ]
        };
        (await tools.CheckAsync(document, _ct)).Should().BeEmpty();
        calls.Should().Be(0);

        var catalog = await tools.CatalogAsync(_ct);
        var options = catalog.Find("parse")!.Fields.Single(f => f.Key == "Format").Options!;
        options.Single(o => o.Value == "MARKITDOWN").DisabledReason.Should().Be("Unsupported host");
        options.Single(o => o.Value == "ODS").DisabledReason.Should().BeNull();
        document.Nodes[0].Disabled = false;
        (await tools.CheckAsync(document, _ct)).Should().ContainSingle().Which.Message.Should().Be("Unsupported host");
        calls.Should().Be(1);
    }

    [Fact]
    public async Task WorkflowSaveRespectsHostAvailability()
    {
        using var client = await factory.CreateAdminClientAsync();
        var catalog = await client.GetFromJsonAsync<JsonObject>("/api/workflows/catalog", _ct);
        var parse = catalog!["nodes"]!.AsArray().Single(n => n!["type"]!.GetValue<string>() == "parse");
        var format = parse!["fields"]!.AsArray().Single(f => f!["key"]!.GetValue<string>() == "Format");
        var option = format!["options"]!.AsArray().Single(o => o!["value"]!.GetValue<string>() == "MARKITDOWN");
        var reason = option!["disabledReason"]?.GetValue<string>();
        var draft = new
        {
            name = $"Convert {Guid.NewGuid():N}",
            nodes = new[] { TestWorkflows.Node("start", "manual"), TestWorkflows.Node("file", "parse", new() { ["Format"] = "MARKITDOWN" }) },
            edges = new[] { TestWorkflows.Edge("start", "file") }
        };

        var errors = await (await client.PostAsJsonAsync("/api/workflows/check", draft, _ct)).Content.ReadFromJsonAsync<JsonArray>(_ct);
        var saved = await client.PostAsJsonAsync("/api/workflows", draft, _ct);
        if (reason is null)
        {
            errors.Should().BeEmpty();
            saved.StatusCode.Should().Be(HttpStatusCode.Created);
            return;
        }
        errors!.Single()!["message"]!.GetValue<string>().Should().Be(reason);
        saved.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await saved.Content.ReadAsStringAsync(_ct)).Should().Contain(reason);
    }
}
