using System.Collections;
using System.Globalization;
using System.Text.Json;

namespace Reef.Core.Workflows.Engine;

// Numeric compare when both parse
public static class RowValues
{
    public static string Text(object? value) => value switch
    {
        null or DBNull => "",
        DateTime date => date.ToString("O", CultureInfo.InvariantCulture),
        DateTimeOffset date => date.ToString("O", CultureInfo.InvariantCulture),
        DateOnly date => date.ToString("O", CultureInfo.InvariantCulture),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => Flat(value)?.ToString() ?? ""
    };

    // Nested item values leave the engine as json text for sql, files and mail
    public static object? Flat(object? value) => value is IDictionary or (IList and not byte[]) ? JsonSerializer.Serialize(value) : value;

    // Path name.first reads a nested value unless a column has that exact name
    public static object? Get(Dictionary<string, object?> row, string path) =>
        row.TryGetValue(path, out var value) ? value : Find(row, path, out var nested) ? nested : null;

    // Keys can contain dots so the longest matching key goes first
    private static bool Find(object? value, string path, out object? found)
    {
        for (var end = path.Length; end > 0; end = path.LastIndexOf('.', end - 1))
        {
            if (!Step(value, path[..end], out found))
                continue;
            if (end == path.Length || Find(found, path[(end + 1)..], out found))
                return true;
        }
        found = null;
        return false;
    }

    private static bool Step(object? value, string key, out object? next)
    {
        next = null;
        if (value is IDictionary<string, object?> map)
            return map.TryGetValue(key, out next);
        if (value is not IList list || !int.TryParse(key, out var index) || index < 0 || index >= list.Count)
            return false;
        next = list[index];
        return true;
    }

    public static Dictionary<string, object?> Flat(Dictionary<string, object?> row) => row.ToDictionary(c => c.Key, c => Flat(c.Value));

    public static bool Matches(object? value, string op, string expected)
    {
        var text = Text(value);
        return op switch
        {
            "equals" => Compare(text, expected) == 0,
            "notEquals" => Compare(text, expected) != 0,
            "contains" => text.Contains(expected, StringComparison.OrdinalIgnoreCase),
            "greaterThan" => Compare(text, expected) > 0,
            "lessThan" => Compare(text, expected) < 0,
            "isEmpty" => text.Length == 0,
            "isNotEmpty" => text.Length > 0,
            _ => false
        };
    }

    public static bool IsNumber(string text) => decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out _);

    public static int Compare(string left, string right) =>
        decimal.TryParse(left, NumberStyles.Number, CultureInfo.InvariantCulture, out var a) && decimal.TryParse(right, NumberStyles.Number, CultureInfo.InvariantCulture, out var b)
            ? a.CompareTo(b)
            : string.Compare(left, right, StringComparison.OrdinalIgnoreCase);
}
