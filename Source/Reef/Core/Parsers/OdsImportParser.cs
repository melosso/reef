using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Xml;
using System.Xml.Linq;
using Reef.Core.Models;

namespace Reef.Core.Parsers;

internal sealed class OdsImportParser : IImportParser
{
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    private static readonly XNamespace Text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";

    public async IAsyncEnumerable<ParsedRow> ParseAsync(Stream content, ImportFormatConfig config, [EnumeratorCancellation] CancellationToken ct = default)
    {
        await Task.CompletedTask;
        using var archive = Open(content);
        using var xml = archive.GetEntry("content.xml")?.Open() ?? throw InvalidFile();
        using var reader = XmlReader.Create(xml, new XmlReaderSettings { MaxCharactersInDocument = 200_000_000 });
        var hidden = new HashSet<string>();
        while (reader.Read())
        {
            ct.ThrowIfCancellationRequested();
            if (reader.IsStartElement("style", Style.NamespaceName) && reader.GetAttribute("family", Style.NamespaceName) == "table")
            {
                using var subtree = reader.ReadSubtree();
                var style = XElement.Load(subtree);
                if ((string?)style.Element(Style + "table-properties")?.Attribute(Table + "display") == "false")
                    hidden.Add((string?)style.Attribute(Style + "name") ?? "");
            }
            if (reader.IsStartElement("spreadsheet", Office.NamespaceName))
                break;
        }
        if (reader.EOF)
            throw InvalidFile();

        using var spreadsheet = reader.ReadSubtree();
        while (spreadsheet.ReadToFollowing("table", Table.NamespaceName))
        {
            using var sheet = spreadsheet.ReadSubtree();
            sheet.Read();
            if (hidden.Contains(sheet.GetAttribute("style-name", Table.NamespaceName) ?? ""))
                continue;

            var rows = new SpreadsheetRows(config);
            var line = 0;
            long cells = 0;
            while (sheet.ReadToFollowing("table-row", Table.NamespaceName))
            {
                ct.ThrowIfCancellationRequested();
                using var subtree = sheet.ReadSubtree();
                var row = XElement.Load(subtree, LoadOptions.PreserveWhitespace);
                var first = line + 1;
                line += Repeat(row, "rows", 1_048_576 - line);
                if (line <= config.SkipRows)
                    continue;

                var values = new SortedDictionary<int, object?>();
                var column = 0;
                foreach (var cell in row.Elements().Where(c => c.Name == Table + "table-cell" || c.Name == Table + "covered-table-cell"))
                {
                    var end = column + Repeat(cell, "columns", 16_384 - column);
                    if (cell.Name == Table + "table-cell" && rows.Normalize(Value(cell)) is { } value)
                        for (var i = column; i < end; i++)
                            values[i] = value;
                    column = end;
                }
                if (values.Count == 0)
                    continue;
                for (var i = Math.Max(first, config.SkipRows + 1); i <= line; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    if (rows.Parse(values, i) is not { } parsed)
                        continue;
                    cells += parsed.Columns.Count;
                    if (cells > 10_000_000)
                        throw new InvalidDataException("The expanded ODS sheet exceeds ten million cells");
                    yield return parsed;
                }
            }
            yield break;
        }
        throw new InvalidDataException("The ODS file has no visible sheet");
    }

    private static ZipArchive Open(Stream content)
    {
        try
        {
            return new ZipArchive(content, ZipArchiveMode.Read, leaveOpen: true);
        }
        catch (InvalidDataException ex)
        {
            throw InvalidFile(ex);
        }
    }

    private static InvalidDataException InvalidFile(Exception? inner = null) =>
        new("The file is not an OpenDocument spreadsheet (.ods)", inner);

    private static int Repeat(XElement element, string dimension, int remaining)
    {
        var raw = (string?)element.Attribute(Table + $"number-{dimension}-repeated") ?? "1";
        return int.TryParse(raw, out var count) && count > 0 && count <= remaining
            ? count : throw new InvalidDataException($"Invalid ODS {dimension} repeat count");
    }

    private static object? Value(XElement cell) => (string?)cell.Attribute(Office + "value-type") switch
    {
        "float" or "percentage" or "currency" when cell.Attribute(Office + "value") is { } number => SpreadsheetRows.Number(number.Value),
        "boolean" => (bool?)cell.Attribute(Office + "boolean-value"),
        "date" => (DateTime?)cell.Attribute(Office + "date-value"),
        "time" => ((TimeSpan?)cell.Attribute(Office + "time-value"))?.ToString("c"),
        _ => (string?)cell.Attribute(Office + "string-value") ?? string.Join("\n", cell.Elements(Text + "p").Select(Paragraph))
    };

    private static string Paragraph(XElement paragraph)
    {
        var text = new System.Text.StringBuilder();
        foreach (var node in paragraph.DescendantNodes())
        {
            if (node is XText literal)
                text.Append(literal.Value);
            else if (node is XElement element && element.Name.Namespace == Text)
            {
                switch (element.Name.LocalName)
                {
                    case "tab": text.Append('\t'); break;
                    case "line-break": text.Append('\n'); break;
                    case "s":
                        var count = (int?)element.Attribute(Text + "c") ?? 1;
                        if (count < 1 || count > 1_000_000 - text.Length)
                            throw new InvalidDataException("Invalid ODS space repeat count");
                        text.Append(' ', count);
                        break;
                }
            }
        }
        return text.ToString();
    }
}
