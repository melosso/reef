using FluentAssertions;
using Reef.Core.Models;
using Reef.Core.Parsers;
using Reef.Tests.Helpers;

namespace Reef.Tests.Parsers;

public class ExcelImportParserTests
{
    private static async Task<List<ParsedRow>> ReadAsync(byte[] file, ImportFormatConfig? config = null)
    {
        using var stream = new MemoryStream(file);
        var rows = new List<ParsedRow>();
        await foreach (var row in new ExcelImportParser().ParseAsync(stream, config ?? new(), TestContext.Current.CancellationToken))
            rows.Add(row);
        return rows;
    }

    [Fact]
    public async Task Parse_MixedCells_KeepsColumnsAndTypes()
    {
        var file = ExcelFiles.Create(
            [ExcelFiles.Text("A1", "emails"), ExcelFiles.Text("B1", "total"), ExcelFiles.Text("C1", "since"), ExcelFiles.Text("D1", "note")],
            [ExcelFiles.Text("A2", " a@example.com "), ExcelFiles.Number("B2", "12.5"), ExcelFiles.Number("C2", "46013", 1), ExcelFiles.Shared("D2")],
            [ExcelFiles.Text("A3", "")],
            [ExcelFiles.Number("B4", "7")]);

        var rows = await ReadAsync(file);

        rows.Should().HaveCount(2);
        rows[0].Columns.Should().Equal(new Dictionary<string, object?> { ["emails"] = "a@example.com", ["total"] = 12.5m, ["since"] = new DateTime(2025, 12, 22), ["note"] = "shared" });
        rows[1].Columns.Should().Equal(new Dictionary<string, object?> { ["emails"] = null, ["total"] = 7L, ["since"] = null, ["note"] = null });
        rows[1].LineNumber.Should().Be(4);
    }

    [Fact]
    public async Task Parse_WithoutHeader_NamesColumnsByPosition()
    {
        var rows = await ReadAsync(ExcelFiles.Create([ExcelFiles.Text("A1", "title")], [ExcelFiles.Text("A2", "x"), ExcelFiles.Number("C2", "3")]), new() { HasHeader = false, SkipRows = 1 });

        rows.Should().ContainSingle().Which.Columns.Should().Equal(new Dictionary<string, object?> { ["Col1"] = "x", ["Col2"] = null, ["Col3"] = 3L });
    }

    [Fact]
    public async Task Parse_OtherFile_ExplainsTheFormat()
    {
        var act = () => ReadAsync("emails\na@example.com"u8.ToArray());

        (await act.Should().ThrowAsync<InvalidDataException>()).WithMessage("The file is not an Excel workbook (.xlsx)");
    }
}
