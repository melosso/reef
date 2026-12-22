using Dapper;
using Microsoft.Data.Sqlite;
using Reef.Legacy.Conversion;
using Reef.Legacy.Import.Models;
using Reef.Legacy.Import.Exceptions;

namespace Reef.Legacy.Import;

internal static class ImportPreflight
{
    public static async Task<ImportInventory> CheckAsync(string connectionString, string keyDirectory, CancellationToken ct)
    {
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(ct);
        var hasUlids = await LegacySchema.HasUlidsAsync(db, ct);
        var (rows, assigned) = await LegacyIdentityMap.BuildAsync(db, hasUlids, ct);
        await LegacyReferences.CheckAsync(db, ct);
        foreach (var table in new[] { "ProfileDependencies", "JobDependencies", "ProfileParameters", "ProfileTransformations", "ScheduledTasks" })
        {
            if (rows[table] != 0)
                throw new ImportCheckException($"{table} has {rows[table]} records that need manual review before conversion.");
        }

        // Sync history is saved when v0.5.2 finishes these, so they would be queued again
        const string unfinished = "SELECT count(*) FROM PendingEmailApprovals WHERE Status = 'Pending' OR (Status IN ('Approved', 'Skipped') AND SentAt IS NULL)";
        if (await db.ExecuteScalarAsync<long>(new CommandDefinition(unfinished, cancellationToken: ct)) is > 0 and var waiting)
            throw new ImportCheckException($"{waiting} email approvals are unfinished. Approve, skip or reject them in v0.5.2 and wait until they are sent.");

        var credentials = new LegacyCredentials(keyDirectory);
        await credentials.CheckAsync(db, ct);
        var reader = new LegacyProfileReader(new DatabaseConfig { ConnectionString = connectionString });
        var workflows = await new WorkflowPreview(reader, credentials).CheckAsync(ct);
        return new ImportInventory(rows, assigned, credentials.Verified, workflows);
    }
}
