using System.Text;
using FluentAssertions;
using Reef.Core.Models;
using Reef.Core.Parsers;

namespace Reef.Tests.Import;

public class YamlImportParserTests
{
    private static async Task<List<ParsedRow>> ReadAsync(string yaml)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(yaml));
        var rows = new List<ParsedRow>();
        await foreach (var row in new YamlImportParser().ParseAsync(stream, new(), TestContext.Current.CancellationToken))
            rows.Add(row);
        return rows;
    }

    [Fact]
    public async Task ParseAsync_SharedAlias_ExpandsInEveryRow()
    {
        var rows = await ReadAsync("- a: &x {city: Oslo}\n- a: *x\n");

        rows.Should().HaveCount(2);
        rows[1].Columns["a"].Should().BeEquivalentTo(new Dictionary<string, object?> { ["city"] = "Oslo" });
    }

    [Fact]
    public async Task ParseAsync_AliasBomb_ReportsAnError()
    {
        var yaml = new StringBuilder("l0: &l0 [x]\n");
        for (var i = 1; i <= 9; i++)
            yaml.Append($"l{i}: &l{i} [{string.Join(", ", Enumerable.Repeat($"*l{i - 1}", 10))}]\n");

        var rows = await ReadAsync(yaml.ToString());

        rows.Should().ContainSingle().Which.ParseError.Should().Contain("aliases");
    }

    [Fact]
    public async Task ParseAsync_AliasToItself_ReportsAnError() =>
        (await ReadAsync("a: &a [*a]\n")).Should().ContainSingle().Which.ParseError.Should().NotBeNullOrEmpty();
}
