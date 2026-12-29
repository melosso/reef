using System.Globalization;
using System.Text;
using Reef.Core.Formatters.Models;
using Reef.Helpers;

namespace Reef.Core.Formatters;

public sealed class CsvWriter(CsvStyle style)
{
    public async Task WriteAsync(Stream stream, IReadOnlyList<string> columns, IEnumerable<IReadOnlyDictionary<string, object?>> rows, bool header = true, CancellationToken ct = default)
    {
        // Added rows need no byte order mark, the file has its own
        var name = !header && style.Encoding == TextEncodings.Utf8Bom ? "UTF-8" : style.Encoding;
        var writer = new StreamWriter(stream, TextEncodings.Get(name, strict: true), leaveOpen: true);
        try
        {
            if (header)
                await writer.WriteLineAsync(string.Join(style.Delimiter, columns.Select(Text)));
            foreach (var row in rows)
            {
                ct.ThrowIfCancellationRequested();
                await writer.WriteLineAsync(string.Join(style.Delimiter, columns.Select(c => Cell(row.GetValueOrDefault(c)))));
            }
            await writer.FlushAsync(ct);
        }
        catch (EncoderFallbackException ex)
        {
            var character = ex.CharUnknown == default ? new string([ex.CharUnknownHigh, ex.CharUnknownLow]) : ex.CharUnknown.ToString();
            throw new InvalidOperationException($"The encoding {style.Encoding} has no character {character}. Choose UTF-8", ex);
        }
    }

    public string Cell(object? value) => value is string text ? Text(text) : Escape(Plain(value));

    private string Plain(object? value) => value switch
    {
        DateOnly day when style.DateFormat.Length > 0 => day.ToDateTime(default).ToString(style.DateFormat, CultureInfo.InvariantCulture),
        decimal or double or float => ((IFormattable)value).ToString(null, style.Numbers),
        _ => FileText.Of(value, style.DateFormat.Length > 0 ? style.DateFormat : "yyyy-MM-dd HH:mm:ss")
    };

    // Spreadsheets would run the text as a formula
    public string Guard(string value) =>
        value.Length > 1 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r' && !double.TryParse(value, NumberStyles.Float | NumberStyles.AllowThousands, style.Numbers, out _)
            ? "'" + value
            : value;

    private string Text(string? value) => Escape(Guard(value ?? ""));

    private string Escape(string value) =>
        value.Contains(style.Delimiter) || value.AsSpan().ContainsAny("\"\n\r") ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
}
