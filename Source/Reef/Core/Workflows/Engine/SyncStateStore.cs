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

    // Null means a run is active and would write its rows back
    public async Task<int?> ResetAsync(int workflowId, WorkflowNode node, SyncStateFilter filter, CancellationToken ct)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        await db.OpenAsync(ct);
        await using var transaction = await db.BeginTransactionAsync(ct);
        if (await db.ExecuteScalarAsync<bool>(new CommandDefinition("SELECT EXISTS (SELECT 1 FROM WorkflowExecutions WHERE WorkflowId = @workflowId AND Status = @status)",
            new { workflowId, status = WorkflowRunStatus.Running }, transaction, cancellationToken: ct)))
            return null;
        var removed = await db.ExecuteAsync(new CommandDefinition($"DELETE {Matching}", Values(workflowId, node, filter), transaction, cancellationToken: ct));
        await transaction.CommitAsync(ct);
        return removed;
    }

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
