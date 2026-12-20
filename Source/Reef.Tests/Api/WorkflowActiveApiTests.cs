using System.Net;
using System.Text.Json.Nodes;
using FluentAssertions;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class WorkflowActiveApiTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task SwitchingActiveChangesNothingElse()
    {
        var client = await factory.CreateAdminClientAsync();
        var created = await client.PostAsJsonAsync("/api/workflows", new JsonObject
        {
            ["name"] = $"Switch {Guid.NewGuid():N}",
            ["active"] = false,
            ["maxPasses"] = 25,
            ["nodes"] = new JsonArray(new JsonObject
            {
                ["id"] = "tick",
                ["type"] = "schedule",
                ["x"] = 40,
                ["y"] = 80,
                ["config"] = new JsonObject { ["Repeat"] = "Interval", ["EveryMinutes"] = 5 }
            }),
            ["edges"] = new JsonArray()
        }, _ct);
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(_ct));
        var before = (await created.Content.ReadFromJsonAsync<JsonObject>(_ct))!;
        var url = $"/api/workflows/{before["id"]!.GetValue<string>()}";

        (await client.PutAsJsonAsync($"{url}/active", new { active = true }, _ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var after = (await client.GetFromJsonAsync<JsonObject>(url, _ct))!;
        after["active"]!.GetValue<bool>().Should().BeTrue();
        foreach (var field in new[] { "name", "nodes", "edges", "notes", "maxPasses" })
            JsonNode.DeepEquals(after[field], before[field]).Should().BeTrue(field);

        (await client.PutAsJsonAsync($"{url}/active", new { active = false }, _ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.GetFromJsonAsync<JsonObject>(url, _ct))!["active"]!.GetValue<bool>().Should().BeFalse();

        (await client.PutAsJsonAsync($"{url}/active", new { }, _ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await client.DeleteAsync(url, _ct);
        (await client.PutAsJsonAsync($"{url}/active", new { active = true }, _ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
