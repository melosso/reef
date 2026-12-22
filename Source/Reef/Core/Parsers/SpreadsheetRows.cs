using System.Globalization;
using Reef.Core.Models;

namespace Reef.Core.Parsers;

internal sealed class SpreadsheetRows(ImportFormatConfig config)
{
    private List<string>? headers;

    public object? Normalize(object? value)
    {
        if (value is not string text)
            return value;
        if (config.TrimWhitespace)
            text = text.Trim();
        return text == "" || text == config.NullValue ? null : text;
    }

    public ParsedRow? Parse(SortedDictionary<int, object?> values, int line)
    {
        if (values.Values.All(v => v is null))
            return null;

        if (headers is null)
        {
            headers = [.. Enumerable.Range(0, values.Keys.Last() + 1).Select(i => config.HasHeader && values.GetValueOrDefault(i) is { } name
                ? Convert.ToString(name, CultureInfo.InvariantCulture)!
                : $"Col{i + 1}")];
            if (config.HasHeader)
                return null;
        }
        var parsed = new ParsedRow { LineNumber = line };
        for (var i = 0; i < headers.Count; i++)
            parsed.Columns[headers[i]] = values.GetValueOrDefault(i);
        return parsed;
    }

    public static object Number(string raw, bool isDate = false, int offset = 0)
    {
        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
            return raw;
        if (cell.StyleIndex is { } style && dates.Contains(style.Value) && number + offset is >= 0 and < 2958466)
            return number < 1 ? TimeOnly.FromTimeSpan(TimeSpan.FromDays(number)).ToString("HH:mm:ss", CultureInfo.InvariantCulture) : DateTime.FromOADate(number + offset);
        return long.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var whole) ? whole
            : decimal.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var exact) ? exact
            : number;
    }
}
