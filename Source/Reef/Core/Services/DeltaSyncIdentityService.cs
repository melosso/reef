using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Reef.Core.Models;

namespace Reef.Core.Services;

public sealed class DeltaSyncIdentityService
{
    public const string RowHashColumn = "_ReefRowHash";

    // A culture gives the ids and hashes of versions that used the language of the server
    public IEnumerable<(Dictionary<string, object> Row, string? Id, string Hash)> ResolveRows(
        List<Dictionary<string, object>> rows, string[] columns, DeltaSyncConfig config, CultureInfo? culture = null)
    {
        if (config.DuplicateStrategy != "CompositeHash")
        {
            foreach (var row in rows)
            {
                var (id, hash) = Resolve(row, columns, config, culture);
                yield return (row, id, hash);
            }
            yield break;
        }

        var groups = rows.Select(row => (Row: row, Identity: Resolve(row, columns, config, culture))).GroupBy(r => r.Identity.Id);
        foreach (var group in groups)
        {
            var first = group.First();
            if (config.MatchEntireRow)
            {
                yield return (first.Row, group.Key, first.Identity.Hash);
                continue;
            }

            var hashes = group.Select(r => r.Identity.Hash).Order(StringComparer.Ordinal).ToArray();
            var hash = hashes.Length == 1 ? hashes[0] : CalculateHash(string.Concat(hashes), config.HashAlgorithm);
            foreach (var item in group)
                yield return (item.Row, group.Key, hash);
        }
    }

    private (string? Id, string Hash) Resolve(Dictionary<string, object> row, string[] columns, DeltaSyncConfig config, CultureInfo? culture)
    {
        if (config.MatchEntireRow)
        {
            var hash = RowHash(row, config, culture);
            if (row.Keys.Contains(RowHashColumn, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Column {RowHashColumn} is reserved for entire row matching");
            row.Add(RowHashColumn, hash);
            return (hash, hash);
        }

        foreach (var column in columns)
        {
            if (row.ContainsKey(column)) continue;
            var actual = row.Keys.FirstOrDefault(k => k.Equals(column, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException($"Key column {column} is missing from a row");
            row.Remove(actual, out var value);
            row[column] = value!;
        }

        foreach (var column in columns.Where(c => row[c] is null or DBNull))
        {
            if (config.NullStrategy == "Skip") return (null, "");
            if (config.NullStrategy is not ("Generate" or "GenerateHash"))
                throw new InvalidOperationException($"Key column {column} contains a null value");
            row[column] = "GENERATED_" + RowHash(row, config, culture);
        }

        var id = Key(columns.Select(c => row[c]), config.ReefIdNormalization, culture);
        if (columns.Length > 1) return (id, RowHash(row, config, culture));

        // Preserve hashes saved by single key workflows
        // shortcut: text that holds the next column name can hash alike, use RowHash when old state may be sent again
        var text = new StringBuilder($"REEFID:{id}|");
        foreach (var key in row.Keys.Order(culture is null ? StringComparer.Ordinal : StringComparer.Create(culture, false)))
            text.Append($"{key}={(row[key] is "NULL" ? "\"NULL\"" : NormalizeValueForHash(row[key], config, culture))};");
        return (id, CalculateHash(text.ToString(), config.HashAlgorithm));
    }

    private static string RowHash(Dictionary<string, object> row, DeltaSyncConfig config, CultureInfo? culture)
    {
        var fields = row.OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => new
        {
            c.Key,
            Type = c.Value is null or DBNull ? null : c.Value.GetType().Name,
            Value = c.Value is null or DBNull ? null : NormalizeValueForHash(c.Value, config, culture)
        });
        return CalculateHash(JsonSerializer.Serialize(fields), config.HashAlgorithm);
    }

    public static string Key(IEnumerable<object> values, string normalization, CultureInfo? culture = null)
    {
        var parts = values.Select(v => NormalizeReefId(v, normalization, culture)).ToArray();
        return parts.Length == 1 ? parts[0] : JsonSerializer.Serialize(parts);
    }

    public static Dictionary<string, object> DeletedRow(string id, string[] columns)
    {
        if (columns.Length == 0) return new() { [RowHashColumn] = id };
        if (columns.Length == 1) return new() { [columns[0]] = id };
        var parts = JsonSerializer.Deserialize<string[]>(id)!;
        return columns.Zip(parts).ToDictionary(p => p.First, p => (object)p.Second);
    }

    private static string CalculateHash(string input, string algorithm)
    {
        byte[] hashBytes = algorithm.ToUpperInvariant() switch
        {
            "SHA256" => SHA256.HashData(Encoding.UTF8.GetBytes(input)),
            "SHA512" => SHA512.HashData(Encoding.UTF8.GetBytes(input)),
            "MD5" => MD5.HashData(Encoding.UTF8.GetBytes(input)),
            _ => SHA256.HashData(Encoding.UTF8.GetBytes(input))
        };

        return Convert.ToHexStringLower(hashBytes);
    }

    private static string Text(object value, CultureInfo? culture) => Convert.ToString(value, culture ?? CultureInfo.InvariantCulture)!;

    internal static string NormalizeReefId(object reefIdValue, string normalization, CultureInfo? culture = null)
    {
        var strValue = Text(reefIdValue, culture);

        if (normalization.Contains("Trim"))
            strValue = strValue.Trim();

        if (normalization.Contains("Lowercase"))
            strValue = strValue.ToLowerInvariant();

        if (normalization.Contains("RemoveWhitespace"))
            strValue = Regex.Replace(strValue, @"\s+", "");

        return strValue;
    }

    private static string NormalizeValueForHash(object value, DeltaSyncConfig config, CultureInfo? culture)
    {
        if (value == null || value == DBNull.Value)
            return "NULL";

        return value switch
        {
            DateTime dt => dt.ToString("O"), // ISO 8601
            DateTimeOffset dto => dto.ToString("O"),
            decimal d => Math.Round(d, config.NumericPrecision).ToString($"F{config.NumericPrecision}", CultureInfo.InvariantCulture),
            double d => Math.Round(d, config.NumericPrecision).ToString($"F{config.NumericPrecision}", CultureInfo.InvariantCulture),
            float f => Math.Round(f, config.NumericPrecision).ToString($"F{config.NumericPrecision}", CultureInfo.InvariantCulture),
            bool b => b ? "TRUE" : "FALSE",
            byte[] bytes => Convert.ToBase64String(bytes),
            string s => NormalizeString(s, config.RemoveNonPrintable),
            _ => Text(value, culture)
        };
    }

    private static string NormalizeString(string input, bool removeNonPrintable)
    {
        if (string.IsNullOrEmpty(input))
            return input;

        // Normalize to Unicode Form C (canonical composition)
        input = input.Normalize(NormalizationForm.FormC);

        // Remove BOM if present
        input = input.TrimStart('\uFEFF');

        // Optionally remove non-printable characters
        if (removeNonPrintable)
        {
            input = Regex.Replace(input, @"[\p{C}]+", "");
        }

        return input;
    }
}
