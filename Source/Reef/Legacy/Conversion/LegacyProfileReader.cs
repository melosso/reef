using Dapper;
using Microsoft.Data.Sqlite;
using Reef.Core.Models;
using Reef.Legacy.Models;

namespace Reef.Legacy.Conversion;

// Profile rows for the cutover
public class LegacyProfileReader(DatabaseConfig config)
{
    public async Task<bool> ExistsAsync(string table, CancellationToken ct = default)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        return await db.ExecuteScalarAsync<bool>(new CommandDefinition("SELECT EXISTS (SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = @table)", new { table }, cancellationToken: ct));
    }

    public async Task<List<Profile>> ExportsAsync(int? id = null, CancellationToken ct = default)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        return [.. await db.QueryAsync<Profile>(new CommandDefinition("SELECT * FROM Profiles WHERE @id IS NULL OR Id = @id ORDER BY Id", new { id }, cancellationToken: ct))];
    }

    public async Task<List<ImportProfile>> ImportsAsync(int? id = null, CancellationToken ct = default)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        return [.. await db.QueryAsync<ImportProfile>(new CommandDefinition("SELECT * FROM ImportProfiles WHERE @id IS NULL OR Id = @id ORDER BY Id", new { id }, cancellationToken: ct))];
    }

    public async Task<List<ImportOutputTarget>> OutputTargetsAsync(int importProfileId, CancellationToken ct = default)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        return [.. await db.QueryAsync<ImportOutputTarget>(new CommandDefinition("""
            SELECT iot.*, d.Name AS DestinationName, CAST(d.Type AS TEXT) AS DestinationType
            FROM ImportOutputTargets iot LEFT JOIN Destinations d ON iot.DestinationId = d.Id
            WHERE iot.ImportProfileId = @importProfileId ORDER BY iot.SortOrder, iot.Id
            """, new { importProfileId }, cancellationToken: ct))];
    }

    public async Task<List<Job>> JobsAsync(string column, int id, CancellationToken ct = default)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        return [.. await db.QueryAsync<Job>(new CommandDefinition($"SELECT * FROM Jobs WHERE {column} = @id", new { id }, cancellationToken: ct))];
    }

    internal async Task<IEnumerable<(string Token, bool Active)>> WebhooksAsync(string column, int id, CancellationToken ct)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        return await db.QueryAsync<(string Token, bool Active)>(new CommandDefinition(
            $"SELECT Token, IsActive FROM WebhookTriggers WHERE {column} = @id ORDER BY Id", new { id }, cancellationToken: ct));
    }

    public async Task CheckSyncOwnersAsync(IEnumerable<int> exports, IEnumerable<int> imports, CancellationToken ct)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        var exportIds = await db.QueryAsync<int>(new CommandDefinition(
            "SELECT DISTINCT ProfileId FROM DeltaSyncState WHERE ProfileId IS NOT NULL", cancellationToken: ct));
        if (exportIds.Except(exports).Any())
            throw new InvalidOperationException("Export Smart Sync history has no matching enabled Smart Sync step.");

        if (!await ExistsAsync("ImportDeltaSyncState", ct))
            return;
        var importIds = await db.QueryAsync<int>(new CommandDefinition(
            "SELECT DISTINCT ImportProfileId FROM ImportDeltaSyncState", cancellationToken: ct));
        if (importIds.Except(imports).Any())
            throw new InvalidOperationException("Import Smart Sync history has no matching enabled Smart Sync step.");
    }
}
