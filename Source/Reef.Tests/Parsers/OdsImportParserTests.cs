using System.IO.Compression;
using FluentAssertions;
using Reef.Core.Models;
using Reef.Core.Parsers;

namespace Reef.Tests.Parsers;

public class OdsImportParserTests
{
    private static async Task<List<ParsedRow>> ReadAsync(string rows, ImportFormatConfig? config = null)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        using (var writer = new StreamWriter(zip.CreateEntry("content.xml").Open()))
            writer.Write($"""
                <office:document-content xmlns:office="urn:oasis:names:tc:opendocument:xmlns:office:1.0"
                  xmlns:table="urn:oasis:names:tc:opendocument:xmlns:table:1.0"
                  xmlns:text="urn:oasis:names:tc:opendocument:xmlns:text:1.0"
                  xmlns:style="urn:oasis:names:tc:opendocument:xmlns:style:1.0">
                  <office:automatic-styles>
                    <style:style style:name="hidden" style:family="table"><style:table-properties table:display="false"/></style:style>
                  </office:automatic-styles>
                  <office:body><office:spreadsheet>
                    <table:table table:style-name="hidden"/>
                    <table:table>{rows}</table:table>
                    <table:table>{rows}</table:table>
                  </office:spreadsheet></office:body>
                </office:document-content>
                """);
        stream.Position = 0;
        return await ImportParserFactory.Create("ods").ParseAsync(stream, config ?? new(), TestContext.Current.CancellationToken).ToListAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Parse_FirstVisibleSheet_KeepsSavedValuesAndLineNumbers()
    {
        var rows = await ReadAsync("""
            <table:table-row>
              <table:table-cell><text:p> name </text:p></table:table-cell>
              <table:table-cell><text:p>total</text:p></table:table-cell>
              <table:table-cell><text:p>date</text:p></table:table-cell>
              <table:table-cell><text:p>active</text:p></table:table-cell>
            </table:table-row>
            <table:table-row table:number-rows-repeated="3"/>
            <table:table-row table:number-rows-repeated="2">
              <table:table-cell><text:p> Alice<text:s text:c="2"/>Smith </text:p></table:table-cell>
              <table:table-cell table:formula="of:=25/2" office:value-type="float" office:value="12.5"><text:p>12,50</text:p></table:table-cell>
              <table:table-cell office:value-type="date" office:date-value="2025-12-22"/>
              <table:table-cell office:value-type="boolean" office:boolean-value="true"/>
              <table:table-cell table:number-columns-repeated="16380"/>
            </table:table-row>
            """);

        rows.Select(r => r.LineNumber).Should().Equal(5, 6);
        rows[0].Columns.Should().Equal(new Dictionary<string, object?>
            { ["name"] = "Alice  Smith", ["total"] = 12.5m, ["date"] = new DateTime(2025, 12, 22), ["active"] = true });
    }

    [Fact]
    public async Task Parse_NoHeader_PreservesRepeatedColumnPositions()
    {
        var rows = await ReadAsync("""
            <table:table-row table:number-rows-repeated="2">
              <table:table-cell table:number-columns-repeated="2"><text:p>NULL</text:p></table:table-cell>
              <table:table-cell office:value-type="float" office:value="3"/>
            </table:table-row>
            """, new() { HasHeader = false, SkipRows = 1, NullValue = "NULL" });

        rows.Should().ContainSingle().Which.Columns.Should().Equal(new Dictionary<string, object?>
            { ["Col1"] = null, ["Col2"] = null, ["Col3"] = 3L });
    }

    [Fact]
    public async Task Parse_ExcessiveRepetition_RejectsSheet()
    {
        var act = () => ReadAsync("""<table:table-row table:number-rows-repeated="2147483647"/>""");
        await act.Should().ThrowAsync<InvalidDataException>();
    }
}
