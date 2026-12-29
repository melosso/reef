using Reef.Core.Formatters;
using System.Text;
using FluentAssertions;
using Reef.Core.Models;
using Reef.Core.Parsers;

namespace Reef.Tests.Import;

public class CsvImportParserTests
{
    private readonly CsvImportParser _parser = new();

    private static Stream ToStream(string text) =>
        new MemoryStream(Encoding.UTF8.GetBytes(text));

    private static ImportFormatConfig DefaultConfig() => new()
    {
        Delimiter = ",",
        HasHeader = true,
        TrimWhitespace = true,
        QuoteChar = "\"",
        Encoding = "UTF-8"
    };

    private static async Task<List<ParsedRow>> CollectAsync(IAsyncEnumerable<ParsedRow> rows)
    {
        var result = new List<ParsedRow>();
        await foreach (var row in rows)
            result.Add(row);
        return result;
    }

    [Fact]
    public async Task ParseAsyncSimpleHeaderedCsvReturnsCorrectRows()
    {
        var csv = "Name,Age,City\nAlice,30,London\nBob,25,Paris\n";
        var rows = await CollectAsync(_parser.ParseAsync(ToStream(csv), DefaultConfig(), TestContext.Current.CancellationToken));

        rows.Should().HaveCount(2);
        rows[0].Columns["Name"].Should().Be("Alice");
        rows[0].Columns["Age"].Should().Be("30");
        rows[0].Columns["City"].Should().Be("London");
        rows[1].Columns["Name"].Should().Be("Bob");
        rows[1].ParseError.Should().BeNull();
    }

    [Fact]
    public async Task ParseAsyncNoHeaderGeneratesColNames()
    {
        var csv = "Alice,30\nBob,25\n";
        var config = DefaultConfig();
        config.HasHeader = false;

        var rows = await CollectAsync(_parser.ParseAsync(ToStream(csv), config, TestContext.Current.CancellationToken));

        rows.Should().HaveCount(2);
        rows[0].Columns.Should().ContainKey("Col1");
        rows[0].Columns.Should().ContainKey("Col2");
        rows[0].Columns["Col1"].Should().Be("Alice");
        rows[0].Columns["Col2"].Should().Be("30");
    }

    [Fact]
    public async Task ParseAsyncQuotedFieldsWithCommaParsesCorrectly()
    {
        var csv = "Name,Address\n\"Smith, John\",\"123 Main St, NY\"\n";
        var rows = await CollectAsync(_parser.ParseAsync(ToStream(csv), DefaultConfig(), TestContext.Current.CancellationToken));

        rows.Should().HaveCount(1);
        rows[0].Columns["Name"].Should().Be("Smith, John");
        rows[0].Columns["Address"].Should().Be("123 Main St, NY");
    }

    [Fact]
    public async Task ParseAsyncEscapedQuotesInFieldParsesCorrectly()
    {
        var csv = "Name,Quote\nAlice,\"He said \"\"hello\"\"\"\n";
        var rows = await CollectAsync(_parser.ParseAsync(ToStream(csv), DefaultConfig(), TestContext.Current.CancellationToken));

        rows.Should().HaveCount(1);
        rows[0].Columns["Quote"].Should().Be("He said \"hello\"");
    }

    [Fact]
    public async Task ParseAsyncTsvWithTabDelimiterParsesCorrectly()
    {
        var tsv = "Name\tAge\tCity\nAlice\t30\tLondon\n";
        var config = DefaultConfig();
        config.Delimiter = "\t";

        var rows = await CollectAsync(_parser.ParseAsync(ToStream(tsv), config, TestContext.Current.CancellationToken));

        rows.Should().HaveCount(1);
        rows[0].Columns["Name"].Should().Be("Alice");
        rows[0].Columns["City"].Should().Be("London");
    }

    [Fact]
    public async Task ParseAsyncNullValueReturnsNullForMatchingFields()
    {
        var csv = "Name,Age\nAlice,\\N\nBob,25\n";
        var config = DefaultConfig();
        config.NullValue = "\\N";

        var rows = await CollectAsync(_parser.ParseAsync(ToStream(csv), config, TestContext.Current.CancellationToken));

        rows.Should().HaveCount(2);
        rows[0].Columns["Age"].Should().BeNull();
        rows[1].Columns["Age"].Should().Be("25");
    }

    [Fact]
    public async Task ParseAsyncSkipRowsSkipsSpecifiedNumberOfRows()
    {
        var csv = "# Comment line\nName,Age\nAlice,30\n";
        var config = DefaultConfig();
        config.SkipRows = 1;

        var rows = await CollectAsync(_parser.ParseAsync(ToStream(csv), config, TestContext.Current.CancellationToken));

        rows.Should().HaveCount(1);
        rows[0].Columns["Name"].Should().Be("Alice");
    }

    [Fact]
    public async Task ParseAsyncEmptyLinesSkipsEmptyLines()
    {
        var csv = "Name,Age\nAlice,30\n\nBob,25\n";
        var rows = await CollectAsync(_parser.ParseAsync(ToStream(csv), DefaultConfig(), TestContext.Current.CancellationToken));

        rows.Should().HaveCount(2);
    }

    [Fact]
    public async Task ParseAsyncTrimWhitespaceTrimsFieldValues()
    {
        var csv = "Name , Age\n Alice , 30 \n";
        var rows = await CollectAsync(_parser.ParseAsync(ToStream(csv), DefaultConfig(), TestContext.Current.CancellationToken));

        rows.Should().HaveCount(1);
        rows[0].Columns["Name"].Should().Be("Alice");
        rows[0].Columns["Age"].Should().Be("30");
    }

    [Fact]
    public async Task ParseAsyncLineNumbersAreAssignedCorrectly()
    {
        var csv = "Name,Age\nAlice,30\nBob,25\n";
        var rows = await CollectAsync(_parser.ParseAsync(ToStream(csv), DefaultConfig(), TestContext.Current.CancellationToken));

        rows[0].LineNumber.Should().Be(2); // header is line 1
        rows[1].LineNumber.Should().Be(3);
    }

    [Fact]
    public async Task ParseAsyncEmptyStreamReturnsNoRows()
    {
        var rows = await CollectAsync(_parser.ParseAsync(ToStream(""), DefaultConfig(), TestContext.Current.CancellationToken));
        rows.Should().BeEmpty();
    }

    [Fact]
    public async Task ParseAsyncHeaderOnlyNoCsvRowsReturnsNoRows()
    {
        var rows = await CollectAsync(_parser.ParseAsync(ToStream("Name,Age\n"), DefaultConfig(), TestContext.Current.CancellationToken));
        rows.Should().BeEmpty();
    }

    [Fact]
    public async Task ParseAsyncFewerColumnsThanHeaderFillsWithEmpty()
    {
        var csv = "Name,Age,City\nAlice,30\n";
        var rows = await CollectAsync(_parser.ParseAsync(ToStream(csv), DefaultConfig(), TestContext.Current.CancellationToken));

        rows.Should().HaveCount(1);
        rows[0].Columns["City"].Should().Be(string.Empty);
    }

    [Fact]
    public async Task ParseAsyncCancellationRequestedThrowsOperationCanceledException()
    {
        var csv = "Name,Age\nAlice,30\nBob,25\nCarol,35\n";
        var cts = new CancellationTokenSource();
        cts.Cancel();

        var act = async () => await CollectAsync(_parser.ParseAsync(ToStream(csv), DefaultConfig(), cts.Token));

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Theory(DisplayName = "A line break inside quotes stays in its field")]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public async Task LineBreakInQuotes(string line)
    {
        var rows = await ReadAsync($"id,note,qty{line}1,\"first {line}{line}second \"\"x\"\", y\",5{line}{line}2,\"\",6{line}3,last,");

        rows.Select(r => r.Columns["id"]).Should().Equal("1", "2", "3");
        rows[0].Columns["note"].Should().Be($"first {line}{line}second \"x\", y");
        rows.Select(r => r.Columns["qty"]).Should().Equal("5", "6", "");
        rows.Select(r => r.LineNumber).Should().Equal(2, 6, 7);
    }

    [Fact(DisplayName = "An open quote is reported with its line")]
    public async Task OpenQuote()
    {
        var rows = await ReadAsync("id,note\n1,a\n2,\"never closed\n3,c\n");

        rows.Should().HaveCount(2);
        rows[0].Columns["note"].Should().Be("a");
        rows[1].ParseError.Should().Contain("line 3").And.Contain("quote");
    }

    [Fact(DisplayName = "An exported file is read back without changes")]
    public async Task ReadsItsOwnExport()
    {
        string[] notes = ["a,b", "say \"hi\"", "one\ntwo", "one\r\ntwo", "\"", "Café €", "", "tab\there", "ends with\n\"quote\"", "O'Brien; x"];
        var path = Path.Combine(AppContext.BaseDirectory, $"export-{Guid.NewGuid():N}.csv");
        try
        {
            (await new CsvFormatter(new()).FormatAsync([.. notes.Select((note, id) => new Dictionary<string, object> { ["id"] = id, ["note"] = note })], path)).Success.Should().BeTrue();
            await using var file = File.OpenRead(path);
            var rows = new List<ParsedRow>();
            await foreach (var row in new CsvImportParser().ParseAsync(file, new ImportFormatConfig { TrimWhitespace = false }, TestContext.Current.CancellationToken))
                rows.Add(row);

            rows.Select(r => r.Columns["note"]).Should().Equal(notes);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static async Task<List<ParsedRow>> ReadAsync(string text)
    {
        var rows = new List<ParsedRow>();
        await foreach (var row in new CsvImportParser().ParseAsync(new MemoryStream(Encoding.UTF8.GetBytes(text)), new ImportFormatConfig(), TestContext.Current.CancellationToken))
            rows.Add(row);
        return rows;
    }
}
