using System.Text;

namespace Reef.Helpers;

public static class TextEncodings
{
    public const string Utf8Bom = "UTF-8-BOM";

    // Strict refuses a character that the encoding cannot hold, otherwise .NET writes a question mark
    public static Encoding Get(string? name, bool strict = false)
    {
        var encoding = name?.ToUpperInvariant() switch
        {
            null or "" or "UTF-8" or "UTF8" => new UTF8Encoding(false),
            Utf8Bom => new UTF8Encoding(true),
            "UTF-16" or "UTF16" or "UNICODE" => Encoding.Unicode,
            "ISO-8859-1" or "LATIN1" => Encoding.Latin1,
            "WINDOWS1250" => CodePagesEncodingProvider.Instance.GetEncoding(1250)!,
            "WINDOWS1252" => CodePagesEncodingProvider.Instance.GetEncoding(1252)!,
            _ => CodePagesEncodingProvider.Instance.GetEncoding(name!) ?? Encoding.GetEncoding(name!)
        };
        if (!strict)
            return encoding;
        encoding = (Encoding)encoding.Clone();
        encoding.EncoderFallback = EncoderFallback.ExceptionFallback;
        return encoding;
    }
}
