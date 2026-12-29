using System.Text;
using System.Text.Json.Nodes;
using FluentAssertions;
using static Reef.Tests.Api.TestWorkflows;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class CsvApiTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private readonly string _path = Path.Combine(factory.DataFolder, $"csv-{Guid.NewGuid():N}.csv");

    [Fact(DisplayName = "A local file holds every row of a large result")]
    public async Task LargeFile()
    {
        await RunAsync(Rows("Array.from({ length: 1201 }, (_, id) => ({ id }))"), Write());

        (await File.ReadAllLinesAsync(_path, _ct)).Should().HaveCount(1202).And.StartWith(["id", "0", "1"]);
    }

    [Theory(DisplayName = "Each region gets its own CSV style")]
    [InlineData(";", ",", "dd.MM.yyyy", "Windows1250", "Żółć", "name;total;day\nŻółć;-1234,5;29.12.2026\n")]
    [InlineData(";", ",", "dd-MM-yyyy", "Windows1252", "Café €", "name;total;day\nCafé €;-1234,5;29-12-2026\n")]
    [InlineData(",", ".", "MM/dd/yyyy", "UTF-8", "Smith, J", "name,total,day\n\"Smith, J\",-1234.5,12/29/2026\n")]
    public async Task Regions(string delimiter, string decimals, string dates, string encoding, string name, string expected)
    {
        var style = new JsonObject { ["delimiter"] = delimiter, ["decimalSeparator"] = decimals, ["dateFormat"] = dates, ["encoding"] = encoding };
        var source = await SourceAsync($"name;total;day\n{name};-1 234,5;29.12.2026\n", Encoding.UTF8);

        await RunAsync(Fetch(source), Parse(Typed()), Write(style));

        (await File.ReadAllTextAsync(_path, Named(encoding), _ct)).ReplaceLineEndings("\n").Should().Be(expected);
    }

    [Fact(DisplayName = "Fetch reads the named file and not a newer one next to it")]
    public async Task NamedFile()
    {
        var named = await SourceAsync("name\nold\n", Encoding.UTF8);
        File.SetLastWriteTimeUtc(named, DateTime.UtcNow.AddDays(-1));
        await SourceAsync("name\nnew\n", Encoding.UTF8);

        var run = await RunAsync(Fetch(named), Parse(new()));

        Items(run, "parse").Single()!["name"]!.GetValue<string>().Should().Be("old");
    }

    [Theory(DisplayName = "Parse reads every encoding it offers")]
    [InlineData("UTF-8", "Żółć €")]
    [InlineData("UTF-8-BOM", "Żółć €")]
    [InlineData("Windows1250", "Żółć €")]
    [InlineData("Windows1252", "Café €")]
    [InlineData("Latin1", "Café")]
    public async Task Encodings(string encoding, string name)
    {
        var source = await SourceAsync($"name\n{name}\n", Named(encoding));

        var run = await RunAsync(Fetch(source), Parse(new() { ["encoding"] = encoding }));

        Items(run, "parse").Single()!["name"]!.GetValue<string>().Should().Be(name);
    }

    [Theory(DisplayName = "A row with a number or date in the wrong style is held back")]
    [InlineData("1,234.56", "29.12.2026")]
    [InlineData("1.234,56", "12/29/2026")]
    public async Task WrongStyle(string total, string day)
    {
        var source = await SourceAsync($"total;day\n{total};{day}\n", Encoding.UTF8);

        var run = await RunAsync(Fetch(source), Parse(Typed()));

        Items(run, "parse").Should().BeEmpty();
        NodeRun(run, "parse")!.ToJsonString().Should().Contain("line 2");
    }

    [Fact(DisplayName = "A character that the encoding cannot hold fails the run")]
    public async Task LostCharacter()
    {
        var run = await RunAsync(false, Rows("[{ name: 'Żółć' }]"), Write(new() { ["encoding"] = "Windows1252" }));

        run["status"]!.GetValue<string>().Should().Be("Failed");
        run["errorMessage"]!.GetValue<string>().Should().Contain("Windows1252");
        File.Exists(_path).Should().BeFalse();
    }

    [Fact(DisplayName = "Added rows follow the columns of the existing file")]
    public async Task Append()
    {
        await File.WriteAllTextAsync(_path, "b,a\n1,2\n", _ct);

        await RunAsync(Rows("[{ a: 4, b: 3 }]"), Write(existing: "Append"));
        var refused = await RunAsync(false, Rows("[{ a: 6, c: 5 }]"), Write(existing: "Append"));

        (await File.ReadAllTextAsync(_path, _ct)).ReplaceLineEndings("\n").Should().Be("b,a\n1,2\n3,4\n");
        refused["errorMessage"]!.GetValue<string>().Should().Contain("c");
    }

    [Fact(DisplayName = "Adding to a broken JSON file keeps that file")]
    public async Task BrokenJson()
    {
        await File.WriteAllTextAsync(_path, "[{ \"a\": 1 ", _ct);
        var write = Write(existing: "Append");
        write["config"]!["FileFormat"] = "JSON";

        var run = await RunAsync(false, Rows("[{ a: 2 }]"), write);

        run["status"]!.GetValue<string>().Should().Be("Failed");
        (await File.ReadAllTextAsync(_path, _ct)).Should().Be("[{ \"a\": 1 ");
    }

    private async Task<string> SourceAsync(string text, Encoding encoding)
    {
        var path = Path.Combine(factory.DataFolder, $"source-{Guid.NewGuid():N}.csv");
        await File.WriteAllTextAsync(path, text, encoding, _ct);
        return path;
    }

    private static Encoding Named(string name) => name switch
    {
        "Latin1" => Encoding.Latin1,
        "Windows1250" => CodePagesEncodingProvider.Instance.GetEncoding(1250)!,
        "Windows1252" => CodePagesEncodingProvider.Instance.GetEncoding(1252)!,
        _ => new UTF8Encoding(name == "UTF-8-BOM")
    };

    private static JsonObject Typed() => new()
    {
        ["delimiter"] = ";", ["numberColumns"] = "total", ["decimalSeparator"] = ",", ["dateColumns"] = "day", ["dateFormat"] = "dd.MM.yyyy"
    };

    private JsonObject Write(JsonObject? csv = null, string existing = "Overwrite") =>
        Node("write", "write", new JsonObject { ["To"] = "LocalFile", ["FilePath"] = _path, ["FileFormat"] = "CSV", ["ExistingFile"] = existing, ["Csv"] = csv });

    private static JsonObject Parse(JsonObject options) => Node("parse", "parse", new JsonObject { ["Format"] = "CSV", ["Options"] = options });

    private static JsonObject Rows(string list) => Node("rows", "command", new JsonObject
    {
        ["Runs"] = "Script", ["Interpreter"] = "node", ["Script"] = $"console.log(JSON.stringify({list}))", ["ReturnRows"] = true
    });

    private static JsonObject Fetch(string path) => Node("fetch", "fetch", new JsonObject { ["From"] = "Local", ["Path"] = path });

    private static JsonArray Items(JsonObject run, string node) => JsonNode.Parse(NodeRun(run, node)!["outputSampleJson"]!.GetValue<string>())!["main"]!["items"]!.AsArray();

    private Task<JsonObject> RunAsync(params JsonObject[] steps) => RunAsync(true, steps);

    private async Task<JsonObject> RunAsync(bool succeeds, params JsonObject[] steps)
    {
        var client = await factory.CreateAdminClientAsync();
        var run = await TestWorkflows.RunAsync(client, await CreateChainAsync(client, steps));
        if (succeeds)
            run["status"]!.GetValue<string>().Should().Be("Success", run["errorMessage"]?.ToString());
        return run;
    }
}
