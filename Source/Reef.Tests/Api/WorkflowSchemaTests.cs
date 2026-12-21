using System.Net;
using System.Text.Json.Nodes;
using Dapper;
using FluentAssertions;
using Microsoft.Data.Sqlite;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public sealed class WorkflowSchemaTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private SqliteConnection Open() => new($"Data Source={Path.Combine(factory.DataFolder, "Reef.db")};Pooling=False");

    [Fact]
    public async Task LegacyGraphsRemainUnchangedUntilSaved()
    {
        var client = await factory.CreateAdminClientAsync();
        var id = await TestWorkflows.CreateChainAsync(client);
        var url = $"/api/workflows/{id}";
        await using var db = Open();
        var original = await db.QuerySingleAsync<string>("""
            UPDATE Workflows SET DocumentJson = json_remove(DocumentJson, '$.schemaVersion')
            WHERE Ulid = @id RETURNING DocumentJson
            """, new { id });

        var graph = (await client.GetFromJsonAsync<JsonObject>(url, _ct))!;
        graph.ContainsKey("schemaVersion").Should().BeFalse();
        (await db.QuerySingleAsync<string>("SELECT DocumentJson FROM Workflows WHERE Ulid = @id", new { id })).Should().Be(original);
        graph["name"] += " edited";
        (await client.PutAsJsonAsync(url, graph, _ct)).EnsureSuccessStatusCode();

        var saved = await db.QuerySingleAsync<(int Schema, int Revision)>(
            "SELECT json_extract(DocumentJson, '$.schemaVersion'), Version FROM Workflows WHERE Ulid = @id", new { id });
        saved.Should().Be((1, 2));
    }

    [Fact(DisplayName = "Broken legacy references allow deactivation and prevent reactivation")]
    public async Task BrokenLegacyReferencesBlockReactivation()
    {
        var client = await factory.CreateAdminClientAsync();
        var id = await TestWorkflows.CreateChainAsync(client);
        var url = $"/api/workflows/{id}/active";
        await using var db = Open();
        await db.ExecuteAsync("""
            UPDATE Workflows SET DocumentJson = json_set(DocumentJson, '$.active', json('true'),
                '$.nodes[0].type', 'query', '$.nodes[0].config.ConnectionId', 2147483647)
            WHERE Ulid = @id
            """, new { id });
        try
        {
            (await client.PutAsJsonAsync(url, new { active = false }, _ct)).EnsureSuccessStatusCode();
            (await client.PutAsJsonAsync(url, new { active = true }, _ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await db.QuerySingleAsync<bool>("SELECT json_extract(DocumentJson, '$.active') FROM Workflows WHERE Ulid = @id", new { id })).Should().BeFalse();
        }
        finally
        {
            await db.ExecuteAsync("DELETE FROM Workflows WHERE Ulid = @id", new { id });
        }
    }

    [Theory(DisplayName = "Unsupported graphs are rejected without being overwritten or deleted")]
    [InlineData("json_set(DocumentJson, '$.schemaVersion', 2)")]
    [InlineData("json_remove(DocumentJson, '$.nodes')")]
    [InlineData("json_set(DocumentJson, '$.nodes[0]', NULL)")]
    [InlineData("json_set(DocumentJson, '$.edges', NULL)")]
    public async Task UnsupportedGraphsRejected(string replacement)
    {
        var client = await factory.CreateAdminClientAsync();
        var id = await TestWorkflows.CreateChainAsync(client);
        var url = $"/api/workflows/{id}";
        var original = await client.GetFromJsonAsync<JsonObject>(url, _ct);
        await using var db = Open();
        var payload = await db.QuerySingleAsync<string>(
            $"UPDATE Workflows SET DocumentJson = {replacement} WHERE Ulid = @id RETURNING DocumentJson", new { id });
        try
        {
            (await client.GetAsync(url, _ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await client.PutAsJsonAsync(url, original, _ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await client.PutAsJsonAsync($"{url}/active", new { active = true }, _ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await client.DeleteAsync(url, _ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await db.QuerySingleAsync<string>("SELECT DocumentJson FROM Workflows WHERE Ulid = @id", new { id })).Should().Be(payload);
        }
        finally
        {
            await db.ExecuteAsync("DELETE FROM Workflows WHERE Ulid = @id", new { id });
        }
    }
}
