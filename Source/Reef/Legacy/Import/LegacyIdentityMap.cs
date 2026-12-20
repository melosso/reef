using Dapper;
using Microsoft.Data.Sqlite;
using Reef.Core.Database;
using Reef.Legacy.Import.Exceptions;

namespace Reef.Legacy.Import;

internal static class LegacyIdentityMap
{
    public static async Task<(Dictionary<string, long> Rows, long Assigned)> BuildAsync(SqliteConnection db, bool hasUlids, CancellationToken ct)
    {
        await db.ExecuteAsync(new CommandDefinition("""
            CREATE TEMP TABLE ImportIds (
                Kind TEXT NOT NULL, LegacyId INTEGER NOT NULL, PublicId TEXT NOT NULL UNIQUE,
                PRIMARY KEY (Kind, LegacyId),
                CHECK (length(PublicId) = 26 AND substr(PublicId, 1, 1) BETWEEN '0' AND '7'
                    AND PublicId NOT GLOB '*[^0123456789ABCDEFGHJKMNPQRSTVWXYZ]*')
            ) WITHOUT ROWID
            """, cancellationToken: ct));

        var tables = await db.QueryAsync<string>(new CommandDefinition("""
            SELECT name FROM sqlite_schema WHERE type = 'table' AND name NOT GLOB 'sqlite_*' ORDER BY name
            """, cancellationToken: ct));
        var rows = new Dictionary<string, long>();
        long assigned = 0;
        var id = hasUlids ? "upper(Ulid)" : "NULL";
        foreach (var table in tables)
        {
            if (!table.All(char.IsAsciiLetterOrDigit))
                throw new ImportCheckException("Unexpected source table name.");
            var name = $"\"{table}\"";
            try
            {
                rows[table] = await db.ExecuteAsync(new CommandDefinition($"""
                    INSERT INTO temp.ImportIds (Kind, LegacyId, PublicId)
                    SELECT @table, Id, coalesce({id}, {UlidMigration.NewUlidSql}) FROM main.{name}
                    """, new { table }, cancellationToken: ct));
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == SQLitePCL.raw.SQLITE_CONSTRAINT)
            {
                throw new ImportCheckException($"Invalid or duplicate public ID in {table}.");
            }

            assigned += hasUlids
                ? await db.ExecuteScalarAsync<long>(new CommandDefinition($"SELECT count(*) FROM main.{name} WHERE Ulid IS NULL", cancellationToken: ct))
                : rows[table];
        }
        return (rows, assigned);
    }
}
