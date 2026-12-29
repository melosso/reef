using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Reef.Core.Models;
using Reef.Helpers;

namespace Reef.Core.Parsers;

/// <summary>
/// Streaming CSV/TSV parser.
/// </summary>
public partial class CsvImportParser : IImportParser
{
    public async IAsyncEnumerable<ParsedRow> ParseAsync(
        Stream content,
        ImportFormatConfig config,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var encoding = TextEncodings.Get(config.Encoding);
        char delimiter = string.IsNullOrEmpty(config.Delimiter) ? ',' : config.Delimiter[0];
        char quoteChar = string.IsNullOrEmpty(config.QuoteChar) ? '"' : config.QuoteChar[0];

        using var reader = new StreamReader(content, encoding, detectEncodingFromByteOrderMarks: true, leaveOpen: true);

        // Skip header rows if configured
        for (int i = 0; i < config.SkipRows; i++)
        {
            if (await reader.ReadLineAsync(ct) == null) break;
        }

        var numbers = Names(config.NumberColumns);
        var dates = Names(config.DateColumns);
        List<string>? headers = null;
        var records = new CsvRecordReader(reader, delimiter, quoteChar, config.TrimWhitespace, config.SkipRows);

        while (records.Read() is { } fields)
        {
            ct.ThrowIfCancellationRequested();
            var lineNumber = records.LineNumber;
            if (records.IsOpen)
            {
                yield return new ParsedRow { LineNumber = lineNumber, ParseError = $"The quote on line {lineNumber} is not closed" };
                yield break;
            }

            if (headers == null)
            {
                if (config.HasHeader)
                {
                    headers = fields;
                    if (Missing() is { } column)
                    {
                        yield return new ParsedRow { LineNumber = lineNumber, ParseError = $"The file has no column {column}" };
                        yield break;
                    }
                    continue; // header row consumed
                }
                else
                {
                    // Auto-generate column names: Col1, Col2, ...
                    headers = Enumerable.Range(1, fields.Count).Select(i => $"Col{i}").ToList();
                }
            }

            var row = new ParsedRow { LineNumber = lineNumber };

            for (int i = 0; i < headers.Count; i++)
            {
                string value = i < fields.Count ? fields[i] : string.Empty;

                // Treat configured null-value string as null
                object? typedValue = (config.NullValue != null && value == config.NullValue)
                    ? (object?)null
                    : value;
                if (typedValue is not null && numbers.Contains(headers[i]))
                {
                    typedValue = null;
                    if (TryNumber(value.Trim(), config.DecimalSeparator == ",", out var number))
                        typedValue = number;
                    else if (!string.IsNullOrWhiteSpace(value))
                        row.ParseError ??= $"{headers[i]} has no number in the chosen style: {value}";
                }
                else if (typedValue is not null && dates.Contains(headers[i]))
                {
                    typedValue = null;
                    if (DateTime.TryParseExact(value.Trim(), config.DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                        typedValue = date;
                    else if (!string.IsNullOrWhiteSpace(value))
                        row.ParseError ??= $"{headers[i]} has no date like {config.DateFormat}: {value}";
                }

                row.Columns[headers[i]] = typedValue;
            }

            yield return row;
        }

        string? Missing() => numbers.Concat(dates).FirstOrDefault(c => !headers.Contains(c, StringComparer.OrdinalIgnoreCase));
    }

    private static HashSet<string> Names(string? list) =>
        new((list ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), StringComparer.OrdinalIgnoreCase);

    private static bool TryNumber(string text, bool comma, out decimal number)
    {
        var compact = Spaces().Replace(text, "");
        var valid = (comma ? CommaNumber() : PointNumber()).IsMatch(compact);
        compact = comma ? compact.Replace(".", "").Replace(',', '.') : compact.Replace(",", "");
        return decimal.TryParse(compact, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out number) && valid;
    }

    // A space only counts between groups of three digits
    [GeneratedRegex(@"(?<=\d)[\s'](?=\d{3}(\D|$))")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"^[+-]?(\d+|\d{1,3}(\.\d{3})+)(,\d+)?$")]
    private static partial Regex CommaNumber();

    [GeneratedRegex(@"^[+-]?(\d+|\d{1,3}(,\d{3})+)(\.\d+)?$")]
    private static partial Regex PointNumber();
}
