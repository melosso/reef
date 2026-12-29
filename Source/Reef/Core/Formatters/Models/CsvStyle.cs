using System.Globalization;
using Reef.Helpers;

namespace Reef.Core.Formatters.Models;

public record CsvStyle
{
    public string Delimiter { get; init; } = ",";
    public string DecimalSeparator { get; init; } = ".";
    public string DateFormat { get; init; } = "";
    public string Encoding { get; init; } = TextEncodings.Utf8Bom;

    public NumberFormatInfo Numbers { get; private init; } = NumberFormatInfo.InvariantInfo;

    public static CsvStyle From(Func<string, string> read)
    {
        var comma = read("decimalSeparator") == ",";
        return new()
        {
            Delimiter = read("delimiter") is { Length: > 0 } delimiter ? delimiter : ",",
            DecimalSeparator = comma ? "," : ".",
            DateFormat = read("dateFormat"),
            Encoding = read("encoding") is { Length: > 0 } encoding ? encoding : TextEncodings.Utf8Bom,
            Numbers = comma ? new() { NumberDecimalSeparator = ",", NumberGroupSeparator = "." } : NumberFormatInfo.InvariantInfo
        };
    }
}
