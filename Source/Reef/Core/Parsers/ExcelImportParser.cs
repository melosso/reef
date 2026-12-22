using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Reef.Core.Models;

namespace Reef.Core.Parsers;

// Reads the first visible sheet, formulas give their last saved result
public partial class ExcelImportParser : IImportParser
{
    // Small archives can unpack to gigabytes
    private const long MaxCharactersInPart = 200_000_000;
    private const int Days1904 = 1462;

    public async IAsyncEnumerable<ParsedRow> ParseAsync(Stream content, ImportFormatConfig config, [EnumeratorCancellation] CancellationToken ct = default)
    {
        await Task.CompletedTask;
        using var document = Open(content);
        var workbook = document.WorkbookPart ?? throw new InvalidDataException("The Excel file has no workbook");
        var sheet = workbook.Workbook?.Descendants<Sheet>().FirstOrDefault(s => s.State is null || s.State.Value == SheetStateValues.Visible);
        if (sheet?.Id?.Value is not { } id || workbook.GetPartById(id) is not WorksheetPart part)
            throw new InvalidDataException("The Excel file has no sheet with rows");

        var shared = SharedStrings(workbook);
        var dates = DateStyles(workbook);
        var offset = workbook.Workbook!.WorkbookProperties?.Date1904?.Value == true ? Days1904 : 0;
        List<string>? headers = null;
        var line = 0;
        using var reader = OpenXmlReader.Create(part);
        while (reader.Read())
        {
            if (reader.ElementType != typeof(Row) || !reader.IsStartElement)
                continue;
            ct.ThrowIfCancellationRequested();
            var row = (Row)reader.LoadCurrentElement()!;
            line = row.RowIndex is { } index ? (int)index.Value : line + 1;
            if (line <= config.SkipRows)
                continue;

            var values = new SortedDictionary<int, object?>();
            foreach (var cell in row.Elements<Cell>())
            {
                var value = Value(cell, shared, dates, offset);
                if (value is string text)
                    value = config.TrimWhitespace ? text.Trim() : text;
                var column = cell.CellReference?.Value is { } reference ? Column(reference) : values.Count == 0 ? 0 : values.Keys.Last() + 1;
                values[column] = value is "" || value is string known && known == config.NullValue ? null : value;
            }
            if (values.Values.All(v => v is null))
                continue;

            if (headers is null)
            {
                headers = [.. Enumerable.Range(0, values.Keys.Last() + 1).Select(i => config.HasHeader && values.GetValueOrDefault(i) is { } name
                    ? Convert.ToString(name, CultureInfo.InvariantCulture)!
                    : $"Col{i + 1}")];
                if (config.HasHeader)
                    continue;
            }
            var parsed = new ParsedRow { LineNumber = line };
            for (var i = 0; i < headers.Count; i++)
                parsed.Columns[headers[i]] = values.GetValueOrDefault(i);
            yield return parsed;
        }
    }

    private static SpreadsheetDocument Open(Stream content)
    {
        try
        {
            return SpreadsheetDocument.Open(content, false, new OpenSettings { MaxCharactersInPart = MaxCharactersInPart });
        }
        catch (Exception ex) when (ex is FileFormatException or OpenXmlPackageException or InvalidDataException)
        {
            throw new InvalidDataException("The file is not an Excel workbook (.xlsx)", ex);
        }
    }

    private static List<string> SharedStrings(WorkbookPart workbook)
    {
        var strings = new List<string>();
        if (workbook.SharedStringTablePart is not { } part)
            return strings;
        using var reader = OpenXmlReader.Create(part);
        while (reader.Read())
        {
            if (reader.ElementType == typeof(SharedStringItem) && reader.IsStartElement)
                strings.Add(Text((SharedStringItem)reader.LoadCurrentElement()!));
        }
        return strings;
    }

    // Phonetic hints for Asian text are not part of the value
    private static string Text(OpenXmlElement element) =>
        string.Concat(element.Descendants<Text>().Where(t => t.Parent is not PhoneticRun).Select(t => t.Text));

    private static HashSet<uint> DateStyles(WorkbookPart workbook)
    {
        var sheet = workbook.WorkbookStylesPart?.Stylesheet;
        var custom = sheet?.NumberingFormats?.Elements<NumberingFormat>()
            .Where(f => f.NumberFormatId is not null && DateParts().IsMatch(Literals().Replace(f.FormatCode?.Value ?? "", "")))
            .Select(f => f.NumberFormatId!.Value).ToHashSet() ?? [];
        return [.. (sheet?.CellFormats?.Elements<CellFormat>() ?? [])
            .Select((format, i) => (Id: format.NumberFormatId?.Value ?? 0, Index: (uint)i))
            .Where(f => f.Id is >= 14 and <= 22 or >= 45 and <= 47 || custom.Contains(f.Id))
            .Select(f => f.Index)];
    }

    private static object? Value(Cell cell, List<string> shared, HashSet<uint> dates, int offset)
    {
        var type = cell.DataType?.Value ?? CellValues.Number;
        if (type == CellValues.InlineString)
            return cell.InlineString is { } inline ? Text(inline) : null;
        if (cell.CellValue?.Text is not { Length: > 0 } raw || type == CellValues.Error)
            return null;
        if (type == CellValues.SharedString)
            return int.TryParse(raw, out var index) && index >= 0 && index < shared.Count ? shared[index] : null;
        if (type == CellValues.Boolean)
            return raw == "1";
        if (type != CellValues.Number)
            return raw;
        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
            return raw;
        if (cell.StyleIndex is { } style && dates.Contains(style.Value) && number + offset is >= 0 and < 2958466)
            return number < 1 ? TimeOnly.FromTimeSpan(TimeSpan.FromDays(number)).ToString("HH:mm:ss", CultureInfo.InvariantCulture) : DateTime.FromOADate(number + offset);
        return long.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var whole) ? whole
            : decimal.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var exact) ? exact
            : number;
    }

    // Letters of a reference such as AB12 count in base 26
    private static int Column(string reference) => reference.TakeWhile(char.IsAsciiLetter).Aggregate(0, (sum, c) => sum * 26 + char.ToUpperInvariant(c) - 'A' + 1) - 1;

    [GeneratedRegex("""\\.|"[^"]*"|\[[^\]]*\]|_.|\*.""")]
    private static partial Regex Literals();

    [GeneratedRegex("[ymdhs]", RegexOptions.IgnoreCase)]
    private static partial Regex DateParts();
}
