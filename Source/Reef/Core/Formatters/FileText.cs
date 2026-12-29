using System.Globalization;

namespace Reef.Core.Formatters;

// Text for files, the same in every server language
public static class FileText
{
    public static string Of(object? value, string dateFormat) => value switch
    {
        null or DBNull => "",
        DateTime date => date.ToString(dateFormat, CultureInfo.InvariantCulture),
        DateTimeOffset date => date.ToString(dateFormat, CultureInfo.InvariantCulture),
        DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        TimeOnly time => time.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
        bool flag => flag ? "true" : "false",
        byte[] bytes => Convert.ToBase64String(bytes),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? ""
    };
}
