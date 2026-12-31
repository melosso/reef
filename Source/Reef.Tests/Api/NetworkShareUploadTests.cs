using System.Text.Json.Nodes;
using FluentAssertions;
using static Reef.Tests.Api.TestWorkflows;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public sealed class NetworkShareUploadTests(ReefApiFactory factory) : IDisposable
{
    private readonly string _share = Directory.CreateTempSubdirectory().FullName;
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_share, true);

    [Fact(DisplayName = "A network share destination replaces the file of the previous run")]
    public async Task ReplacesFile()
    {
        var client = await factory.CreateAdminClientAsync();
        var config = new JsonObject { ["BasePath"] = _share, ["SubFolder"] = "exports" };
        var destination = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/destinations",
            new { name = $"Share {Guid.NewGuid():N}", type = "NetworkShare", configurationJson = config.ToJsonString(), isActive = true }, _ct));

        foreach (var value in new[] { "first", "second" })
        {
            var workflow = await CreateChainAsync(client, Node("rows", "code", new() { ["Code"] = $"return [{{ v: '{value}' }}]" }),
                Node("upload", "destination", new() { ["DestinationId"] = destination, ["Format"] = "JSON", ["FileName"] = "daily/status.json" }));
            var run = await RunAsync(client, workflow);
            run["status"]!.GetValue<string>().Should().Be("Success", run.ToJsonString());
        }

        Directory.GetFiles(_share, "*", SearchOption.AllDirectories).Should().Equal(Path.Combine(_share, "exports", "daily", "status.json"));
        (await File.ReadAllTextAsync(Path.Combine(_share, "exports", "daily", "status.json"), _ct)).Should().Contain("second").And.NotContain("first");
    }
}
