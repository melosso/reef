using System.Runtime.CompilerServices;
using System.Text;
using Reef.Core.Models;

namespace Reef.Core.Parsers;

/// <summary>
/// Streaming CSV/TSV parser.
/// </summary>
public class CsvImportParser : IImportParser
{
    public async IAsyncEnumerable<ParsedRow> ParseAsync(
        Stream content,
        ImportFormatConfig config,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var encoding = GetEncoding(config.Encoding);
        char delimiter = string.IsNullOrEmpty(config.Delimiter) ? ',' : config.Delimiter[0];
        char quoteChar = string.IsNullOrEmpty(config.QuoteChar) ? '"' : config.QuoteChar[0];

        using var reader = new StreamReader(content, encoding, detectEncodingFromByteOrderMarks: true, leaveOpen: true);

        // Skip header rows if configured
        for (int i = 0; i < config.SkipRows; i++)
        {
            if (await reader.ReadLineAsync(ct) == null) break;
        }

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

                row.Columns[headers[i]] = typedValue;
            }

            yield return row;
        }
    }

    private static Encoding GetEncoding(string? name) => name?.ToUpperInvariant() switch
    {
        "UTF-8" or "UTF8" or null => new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        "UTF-16" or "UTF16" or "UNICODE" => Encoding.Unicode,
        "ASCII" => Encoding.ASCII,
        "ISO-8859-1" or "LATIN1" => Encoding.Latin1,
        _ => Encoding.GetEncoding(name!)
    };
}
