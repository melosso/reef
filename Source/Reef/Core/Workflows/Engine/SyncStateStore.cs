using System.Data.Common;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Dapper;
using Microsoft.Data.Sqlite;
using Reef.Core.Services;
using Reef.Core.Workflows.Engine.Executors;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Engine;

public class SyncStateStore(DatabaseConfig config)
{
    private const string Matching = """
        FROM DeltaSyncState WHERE ProfileId IS NULL AND Scope = @scope AND IsDeleted = 0
        AND (@ids IS NULL OR ReefId IN (SELECT value FROM json_each(@ids)))
        AND (@from IS NULL OR FirstSeenAt >= @from) AND (@to IS NULL OR FirstSeenAt <= @to)
        """;

    public async Task<SyncState> MatchAsync(int workflowId, WorkflowNode node, SyncStateFilter filter, CancellationToken ct)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        return await db.QuerySingleAsync<SyncState>(new CommandDefinition($"SELECT COUNT(*) AS Rows, MAX(LastSeenAt) AS LastSeenAt {Matching}", Values(workflowId, node, filter), cancellationToken: ct));
    }

    public async Task<(List<SyncStateRow> Rows, int Total)> PageAsync(int workflowId, WorkflowNode node, string? search, int page, int pageSize, CancellationToken ct)
    {
        const string found = "FROM DeltaSyncState WHERE ProfileId IS NULL AND Scope = @scope AND IsDeleted = 0 AND (@search = '' OR instr(lower(ReefId), lower(@search)) > 0)";
        await using var db = new SqliteConnection(config.ConnectionString);
        var values = new { scope = Scope(workflowId, node), search = search?.Trim() ?? "", pageSize, offset = (page - 1L) * pageSize };
        var total = await db.ExecuteScalarAsync<int>(new CommandDefinition($"SELECT COUNT(*) {found}", values, cancellationToken: ct));
        var rows = await db.QueryAsync<SyncStateRow>(new CommandDefinition($"SELECT ReefId AS Key, FirstSeenAt, LastSeenAt {found} ORDER BY ReefId LIMIT @pageSize OFFSET @offset", values, cancellationToken: ct));
        return (rows.AsList(), total);
    }

    // Null means a run is active and would write its rows back
    public async Task<int?> ResetAsync(int workflowId, WorkflowNode node, SyncStateFilter filter, CancellationToken ct)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        await db.OpenAsync(ct);
        await using var transaction = await db.BeginTransactionAsync(ct);
        if (await IsRunningAsync(db, transaction, workflowId, ct))
            return null;
        var removed = await db.ExecuteAsync(new CommandDefinition($"DELETE {Matching}", Values(workflowId, node, filter), transaction, cancellationToken: ct));
        await transaction.CommitAsync(ct);
        return removed;
    }

    public async IAsyncEnumerable<SyncStateRow> ExportAsync(int workflowId, WorkflowNode node, [EnumeratorCancellation] CancellationToken ct)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        var rows = db.QueryUnbufferedAsync<SyncStateRow>("SELECT ReefId AS Key, RowHash AS Hash, FirstSeenAt, LastSeenAt, CASE WHEN IsDeleted = 1 THEN COALESCE(DeletedAt, LastSeenAt) END AS DeletedAt FROM DeltaSyncState WHERE ProfileId IS NULL AND Scope = @scope ORDER BY Id",
            new { scope = Scope(workflowId, node) });
        await foreach (var row in rows.WithCancellation(ct))
            yield return row;
    }

    // Null means a run is active and would write its rows back
    public async Task<int?> ImportAsync(int workflowId, WorkflowNode node, IReadOnlyCollection<SyncStateRow> rows, bool merge, CancellationToken ct)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        await db.OpenAsync(ct);
        await using var transaction = await db.BeginTransactionAsync(ct);
        if (await IsRunningAsync(db, transaction, workflowId, ct))
            return null;
        await db.ExecuteAsync("DROP TABLE IF EXISTS temp.Incoming; CREATE TEMP TABLE Incoming (Key TEXT PRIMARY KEY, Hash TEXT, FirstSeenAt TEXT, LastSeenAt TEXT, DeletedAt TEXT)", transaction: transaction);
        await db.ExecuteAsync("INSERT INTO temp.Incoming VALUES (@Key, @Hash, @FirstSeenAt, @LastSeenAt, @DeletedAt)", rows, transaction);
        var scope = Scope(workflowId, node);
        if (merge)
            await db.ExecuteAsync(new CommandDefinition("""
                UPDATE DeltaSyncState AS s SET
                    FirstSeenAt = MIN(s.FirstSeenAt, i.FirstSeenAt),
                    LastSeenAt = MAX(s.LastSeenAt, i.LastSeenAt),
                    RowHash = CASE WHEN i.LastSeenAt > s.LastSeenAt THEN i.Hash ELSE s.RowHash END,
                    IsDeleted = CASE WHEN i.LastSeenAt > s.LastSeenAt THEN i.DeletedAt IS NOT NULL ELSE s.IsDeleted END,
                    DeletedAt = CASE WHEN i.LastSeenAt > s.LastSeenAt THEN i.DeletedAt ELSE s.DeletedAt END
                FROM temp.Incoming AS i WHERE s.ProfileId IS NULL AND s.Scope = @scope AND s.ReefId = i.Key
                """, new { scope }, transaction, cancellationToken: ct));
        else
            await db.ExecuteAsync(new CommandDefinition("DELETE FROM DeltaSyncState WHERE ProfileId IS NULL AND Scope = @scope", new { scope }, transaction, cancellationToken: ct));
        await db.ExecuteAsync(new CommandDefinition("""
            INSERT INTO DeltaSyncState (Scope, ReefId, RowHash, FirstSeenAt, LastSeenAt, IsDeleted, DeletedAt)
            SELECT @scope, i.Key, i.Hash, i.FirstSeenAt, i.LastSeenAt, i.DeletedAt IS NOT NULL, i.DeletedAt FROM temp.Incoming AS i
            WHERE NOT EXISTS (SELECT 1 FROM DeltaSyncState s WHERE s.ProfileId IS NULL AND s.Scope = @scope AND s.ReefId = i.Key) ORDER BY i.rowid
            """, new { scope }, transaction, cancellationToken: ct));
        await db.ExecuteAsync("DROP TABLE temp.Incoming", transaction: transaction);
        await transaction.CommitAsync(ct);
        return rows.Count;
    }

    private static Task<bool> IsRunningAsync(SqliteConnection db, DbTransaction transaction, int workflowId, CancellationToken ct) =>
        db.ExecuteScalarAsync<bool>(new CommandDefinition("SELECT EXISTS (SELECT 1 FROM WorkflowExecutions WHERE WorkflowId = @workflowId AND Status = @status)",
            new { workflowId, status = WorkflowRunStatus.Running }, transaction, cancellationToken: ct));

    private static string Scope(int workflowId, WorkflowNode node) => DeltaSyncNodeExecutor.Scope(workflowId, node.Id, DeltaSyncNodeExecutor.Settings(node.Config ?? new()).KeyColumns);

    private static object Values(int workflowId, WorkflowNode node, SyncStateFilter filter)
    {
        var settings = DeltaSyncNodeExecutor.Settings(node.Config ?? new());
        var columns = settings.KeyColumns;
        var ids = filter.Scope == SyncStateScope.Ids ? filter.Ids!.Where(i => !string.IsNullOrWhiteSpace(i))
            .Select(i => columns.Length == 1 ? DeltaSyncIdentityService.NormalizeReefId(i, settings.ReefIdNormalization) : i.Trim()) : null;
        var dates = filter.Scope == SyncStateScope.Dates;
        return new
        {
            scope = DeltaSyncNodeExecutor.Scope(workflowId, node.Id, columns),
            ids = ids is null ? null : JsonSerializer.Serialize(ids),
            from = dates ? Utc(filter.From) : null,
            to = dates ? Utc(filter.To) : null
        };
    }

    private static string? Utc(DateTimeOffset? date) => date?.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
}
