namespace Reef.Core.Database;

public static class SortClause
{
    // Only listed columns reach the SQL, empty values stay last in both directions
    public static string Build(string? sort, bool descending, IReadOnlyDictionary<string, string> columns, string fallback)
    {
        if (sort is null || !columns.TryGetValue(sort, out var column))
            return $"ORDER BY {fallback}";
        return $"ORDER BY NULLIF({column}, '') IS NULL, {column} COLLATE NOCASE {(descending ? "DESC" : "ASC")}, {fallback}";
    }
}
