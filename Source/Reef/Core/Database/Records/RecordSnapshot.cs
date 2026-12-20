using Microsoft.Data.Sqlite;
using SQLitePCL;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Reef.Core.Database.Records;

internal static class RecordSnapshot
{
    private static readonly delegate_authorizer ReadOnly = (_, action, _, _, _, _) =>
        action is raw.SQLITE_READ or raw.SQLITE_SELECT or raw.SQLITE_FUNCTION or raw.SQLITE_RECURSIVE
            ? raw.SQLITE_OK : raw.SQLITE_DENY;

    public static async Task<SqliteConnection> CreateAsync(IAsyncEnumerable<JsonObject> rows, string table, CancellationToken ct)
    {
        var db = new SqliteConnection("Data Source=:memory:;Pooling=False");
        try
        {
            await db.OpenAsync(ct);
            using var command = db.CreateCommand();
            using var insert = db.CreateCommand();
            var fields = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            void Execute(string sql)
            {
                command.CommandText = sql;
                command.ExecuteNonQuery();
            }

            Execute("PRAGMA max_page_count = 65536");
            using (var transaction = db.BeginTransaction())
            {
                command.Transaction = insert.Transaction = transaction;
                await foreach (var row in rows.WithCancellation(ct))
                {
                    ct.ThrowIfCancellationRequested();
                    if (row.Count == 0)
                        throw new InvalidDataException("The record API returned a row without fields.");
                    var previousCount = fields.Count;
                    foreach (var (key, _) in row)
                    {
                        if (!fields.TryAdd(key, fields.Count)) continue;
                        if (key.Length == 0 || key.Contains('\0'))
                            throw new InvalidDataException("Invalid record field name.");
                        Execute(fields.Count == 1
                            ? $"CREATE TABLE records ({Quote(key)})"
                            : $"ALTER TABLE records ADD COLUMN {Quote(key)}");
                        insert.Parameters.Add(new SqliteParameter($"@p{fields.Count}", DBNull.Value));
                    }
                    if (previousCount != fields.Count)
                        insert.CommandText = $"INSERT INTO records VALUES ({string.Join(',', Enumerable.Range(1, fields.Count).Select(i => $"@p{i}"))})";
                    if (row.Select(p => p.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count() != row.Count)
                        throw new InvalidDataException("Record fields must have distinct names ignoring case.");
                    foreach (SqliteParameter parameter in insert.Parameters)
                        parameter.Value = DBNull.Value;
                    foreach (var (key, value) in row)
                        insert.Parameters[fields[key]].Value = Value(value);
                    insert.ExecuteNonQuery();
                }

                if (fields.Count == 0) Execute("CREATE TABLE records (id)");
                if (!table.Equals("records", StringComparison.OrdinalIgnoreCase) && !table.StartsWith("sqlite_", StringComparison.OrdinalIgnoreCase))
                    Execute($"CREATE VIEW {Quote(table)} AS SELECT * FROM records");
                transaction.Commit();
            }

            if (raw.sqlite3_set_authorizer(db.Handle, ReadOnly, null) != raw.SQLITE_OK)
                throw new InvalidOperationException("Could not make the record snapshot read-only.");
            return db;
        }
        catch
        {
            await db.DisposeAsync();
            throw;
        }
    }

    private static string Quote(string name) => $"\"{name.Replace("\"", "\"\"")}\"";

    private static object Value(JsonNode? node) => node?.GetValueKind() switch
    {
        null or JsonValueKind.Null => DBNull.Value,
        JsonValueKind.String => node.GetValue<string>(),
        JsonValueKind.True => 1,
        JsonValueKind.False => 0,
        JsonValueKind.Number when node.AsValue().TryGetValue<long>(out var integer) => integer,
        JsonValueKind.Number => node.GetValue<double>(),
        _ => node.ToJsonString()
    };
}
