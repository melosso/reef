using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Dapper;
using FluentAssertions;
using Microsoft.Data.Sqlite;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class WorkflowRevisionTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task ParallelEditsFromOneVersionHaveOneWinner()
    {
        var client = await factory.CreateAdminClientAsync();
        var url = $"/api/workflows/{await TestWorkflows.CreateChainAsync(client)}";
        var first = (await client.GetFromJsonAsync<JsonObject>(url, _ct))!;
        var second = first.DeepClone();
        first["name"] += " A";
        second["name"] += " B";

        var results = await Task.WhenAll(client.PutAsJsonAsync(url, first, _ct), client.PutAsJsonAsync(url, second, _ct));

        results.Select(r => r.StatusCode).Should().BeEquivalentTo([HttpStatusCode.OK, HttpStatusCode.Conflict]);
        var winner = (await results.Single(r => r.IsSuccessStatusCode).Content.ReadFromJsonAsync<JsonObject>(_ct))!;
        winner["version"]!.GetValue<int>().Should().Be(2);
        JsonNode.DeepEquals(await client.GetFromJsonAsync<JsonObject>(url, _ct), winner).Should().BeTrue();
        var unchanged = await client.PutAsJsonAsync(url, winner, _ct);
        (await unchanged.Content.ReadFromJsonAsync<JsonObject>(_ct))!["version"]!.GetValue<int>().Should().Be(2);
    }

    [Fact(DisplayName = "Activation and webhook rotation invalidate stale edits and keep the stored hash current")]
    public async Task ActivationInvalidatesStaleEdits()
    {
        var client = await factory.CreateAdminClientAsync();
        var created = await client.PostAsJsonAsync("/api/workflows", new
        {
            name = $"Revisions {Guid.NewGuid():N}",
            nodes = new[] { TestWorkflows.Node("hook", "webhook") }
        }, _ct);
        var original = (await created.Content.ReadFromJsonAsync<JsonObject>(_ct))!;
        var id = original["id"]!.GetValue<string>();
        var url = $"/api/workflows/{id}";
        var hook = $"{url}/webhooks/hook/token";
        var activated = await client.PutAsJsonAsync($"{url}/active", new { active = true, version = 1 }, _ct);
        (await activated.Content.ReadFromJsonAsync<JsonObject>(_ct))!["version"]!.GetValue<int>().Should().Be(2);
        await VerifyHashAsync(id, 2);

        (await client.PutAsJsonAsync(url, original, _ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await client.PostAsync($"{hook}?version=1", null, _ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        var token = await client.PostAsync($"{hook}?version=2", null, _ct);
        (await token.Content.ReadFromJsonAsync<JsonObject>(_ct))!["version"]!.GetValue<int>().Should().Be(3);
        (await client.PutAsJsonAsync($"{url}/active", new { active = false, version = 2 }, _ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        await VerifyHashAsync(id, 3);

        var current = (await client.GetFromJsonAsync<JsonObject>(url, _ct))!;
        current["active"]!.GetValue<bool>().Should().BeTrue();
        current["name"] = "Updated " + current["name"];
        (await client.PutAsJsonAsync(url, current, _ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        await VerifyHashAsync(id, 4);
    }

    private async Task VerifyHashAsync(string id, int version)
    {
        await using var db = new SqliteConnection($"Data Source={Path.Combine(factory.DataFolder, "Reef.db")};Pooling=False");
        var row = await db.QuerySingleAsync<(string Json, string Hash, int Version)>(
            "SELECT DocumentJson, Hash, Version FROM Workflows WHERE Ulid = @id", new { id });
        row.Version.Should().Be(version);
        row.Hash.Should().Be(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(row.Json))));
    }
}
