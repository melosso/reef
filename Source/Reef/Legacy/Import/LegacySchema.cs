using System.Security.Cryptography;
using System.Text;
using Dapper;
using Microsoft.Data.Sqlite;
using Reef.Legacy.Import.Exceptions;

namespace Reef.Legacy.Import;

internal static class LegacySchema
{
    // Signatures from the tagged initializer before and after the final two startup steps
    private const string BeforeUlids = "4B29F0698373706F3DFB2ED82EC30207AACCEB96F2CC8F9F5E8F0DFC61607584";
    private const string WithUlids = "443336F4475DB0E9649136B8FA82CC1481DCAB7BA2760A14EC5797E08C305537";

    // Approvals table created before v0.5.2 lacks the rejection columns, which no version writes
    private const string UpgradedApprovals = "61A22EC2A3DE363158B14B3F37CFBD1BDA964FF690846F6C8AFC430BE285F320";

    private const string Structure = """
        SELECT s.name || '.' || c.name || ':' || c.type || ':' || c.[notnull] || ':' || c.pk || ':' || c.hidden AS field
        FROM sqlite_schema s JOIN pragma_table_xinfo(s.name) c
        WHERE s.type = 'table' AND s.name NOT GLOB 'sqlite_*'
        UNION ALL
        SELECT s.name || '.' || f.[from] || '>' || f.[table] || '.' || f.[to]
        FROM sqlite_schema s JOIN pragma_foreign_key_list(s.name) f
        WHERE s.type = 'table' AND s.name NOT GLOB 'sqlite_*'
        ORDER BY field
        """;

    public static async Task<bool> HasUlidsAsync(SqliteConnection db, CancellationToken ct)
    {
        await db.ExecuteAsync(new CommandDefinition("PRAGMA trusted_schema = OFF", cancellationToken: ct));
        if (await db.ExecuteScalarAsync<int>("PRAGMA application_id") != 0 ||
            await db.ExecuteScalarAsync<int>("PRAGMA user_version") != 0 ||
            await db.ExecuteScalarAsync<bool>("SELECT EXISTS(SELECT 1 FROM sqlite_schema WHERE type = 'view' OR sql LIKE 'CREATE VIRTUAL TABLE%')"))
            throw new ImportCheckException("Unsupported database format. Use a v0.5.2 database.");

        var fields = await db.QueryAsync<string>(new CommandDefinition(Structure, cancellationToken: ct));
        var signature = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', fields))));
        if (signature is not (BeforeUlids or WithUlids or UpgradedApprovals))
            throw new ImportCheckException("Unsupported or mixed schema. Expected a complete v0.5.2 database.");

        if (await db.ExecuteScalarAsync<string>(new CommandDefinition("PRAGMA integrity_check(1)", cancellationToken: ct)) != "ok")
            throw new ImportCheckException("SQLite integrity check failed.");
        if (await db.ExecuteScalarAsync<string>(new CommandDefinition("PRAGMA foreign_key_check", cancellationToken: ct)) is not null)
            throw new ImportCheckException("The source contains broken foreign key references.");
        return signature != BeforeUlids;
    }
}
