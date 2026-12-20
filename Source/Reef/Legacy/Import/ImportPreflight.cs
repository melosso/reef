using Microsoft.Data.Sqlite;
using Reef.Legacy.Conversion;
using Reef.Legacy.Import.Models;
using Reef.Legacy.Import.Exceptions;

namespace Reef.Legacy.Import;

internal static class ImportPreflight
{
    public static async Task<ImportInventory> CheckAsync(ImportRequest request, CancellationToken ct)
    {
        using var snapshot = new SourceSnapshot();
        var connectionString = await snapshot.CopyAsync(request, ct);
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

        var credentials = new LegacyCredentials(request.KeyDirectory);
        await credentials.CheckAsync(db, ct);
        var reader = new LegacyProfileReader(new DatabaseConfig { ConnectionString = connectionString });
        var workflows = await new WorkflowPreview(reader, credentials).CheckAsync(ct);
        return new ImportInventory(rows, assigned, credentials.Verified, workflows);
    }
}
