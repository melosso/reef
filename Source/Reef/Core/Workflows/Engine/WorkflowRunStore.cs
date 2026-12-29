using Dapper;
using Microsoft.Data.Sqlite;
using Reef.Core.Database;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Engine;

public class WorkflowRunStore(DatabaseConfig config)
{
    private static readonly Dictionary<string, string> SortColumns = new()
    {
        ["workflow"] = "w.Name",
        ["trigger"] = "e.TriggerNodeId",
        ["status"] = "e.Status",
        ["reason"] = "e.ErrorMessage",
        ["started"] = "e.StartedAt",
        ["duration"] = "(julianday(e.CompletedAt) - julianday(e.StartedAt))"
    };

    public async Task<int> StartAsync(WorkflowExecution run, CancellationToken ct)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        return await db.ExecuteScalarAsync<int>(new CommandDefinition("""
            INSERT INTO WorkflowExecutions (WorkflowId, WorkflowVersion, TriggerNodeId, Status, StartedAt)
            VALUES (@WorkflowId, @WorkflowVersion, @TriggerNodeId, @Status, @StartedAt) RETURNING Id
            """, run, cancellationToken: ct));
    }

    // A saved request has its run row before the run starts
    public async Task StartSavedAsync(WorkflowExecution run, CancellationToken ct)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        run.TriggerJson = await db.ExecuteScalarAsync<string?>(new CommandDefinition(
            "UPDATE WorkflowExecutions SET WorkflowVersion = @WorkflowVersion, Status = @Status, StartedAt = @StartedAt WHERE Id = @Id RETURNING TriggerJson", run, cancellationToken: ct));
    }

    public async Task CompleteAsync(WorkflowExecution run)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        await db.ExecuteAsync("UPDATE WorkflowExecutions SET Status = @Status, CompletedAt = @CompletedAt, ErrorMessage = @ErrorMessage WHERE Id = @Id", run);
    }

    public async Task SaveNodeAsync(NodeRun node)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        node.Id = await db.ExecuteScalarAsync<int>("""
            INSERT INTO NodeRuns (WorkflowExecutionId, NodeId, Iteration, Status, StartedAt, CompletedAt, RowCount, InputSampleJson, OutputSampleJson, ErrorMessage)
            VALUES (@WorkflowExecutionId, @NodeId, @Iteration, @Status, @StartedAt, @CompletedAt, @RowCount, @InputSampleJson, @OutputSampleJson, @ErrorMessage) RETURNING Id
            """, node);
    }

    public async Task UpdateNodeAsync(NodeRun node)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        await db.ExecuteAsync("UPDATE NodeRuns SET Status = @Status, CompletedAt = @CompletedAt, RowCount = @RowCount, OutputSampleJson = @OutputSampleJson, ErrorMessage = @ErrorMessage WHERE Id = @Id", node);
    }

    public async Task<DateTime?> LastStartedAsync(int workflowId, string triggerNodeId, CancellationToken ct)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        return await db.ExecuteScalarAsync<DateTime?>(new CommandDefinition(
            "SELECT MAX(StartedAt) FROM WorkflowExecutions WHERE WorkflowId = @workflowId AND TriggerNodeId = @triggerNodeId", new { workflowId, triggerNodeId }, cancellationToken: ct));
    }

    public async Task<bool> IsRunningAsync(int workflowId, CancellationToken ct)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        return await db.ExecuteScalarAsync<bool>(new CommandDefinition(
            "SELECT EXISTS (SELECT 1 FROM WorkflowExecutions WHERE WorkflowId = @workflowId AND Status = @status)", new { workflowId, status = WorkflowRunStatus.Running }, cancellationToken: ct));
    }

    public async Task<WorkflowExecution?> GetAsync(int id, CancellationToken ct = default)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        var run = await db.QuerySingleOrDefaultAsync<WorkflowExecution>(new CommandDefinition("SELECT e.*, w.Name AS WorkflowName FROM WorkflowExecutions e LEFT JOIN Workflows w ON w.Id = e.WorkflowId WHERE e.Id = @id", new { id }, cancellationToken: ct));
        if (run is not null)
            run.Nodes = [.. await db.QueryAsync<NodeRun>(new CommandDefinition("SELECT * FROM NodeRuns WHERE WorkflowExecutionId = @id ORDER BY Id", new { id }, cancellationToken: ct))];
        return run;
    }

    public async Task<(List<WorkflowExecution> Runs, int Total)> PageAsync(int page, int pageSize, int? workflowId, string? status, string? sort = null, bool descending = false, string? search = null, int? hours = null, CancellationToken ct = default)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        var filter = new { workflowId, status, search, hours, pageSize, offset = (page - 1) * pageSize };
        const string where = """
            LEFT JOIN Workflows w ON w.Id = e.WorkflowId
            WHERE (@workflowId IS NULL OR e.WorkflowId = @workflowId) AND (@status IS NULL OR e.Status = @status)
            AND (COALESCE(@hours, 0) <= 0 OR julianday(e.StartedAt) >= julianday('now', '-' || @hours || ' hours'))
            AND (COALESCE(@search, '') = '' OR instr(lower(COALESCE(w.Name, 'Deleted workflow')), lower(@search)) > 0 OR instr(lower(e.ErrorMessage), lower(@search)) > 0)
            """;
        var total = await db.ExecuteScalarAsync<int>(new CommandDefinition($"SELECT COUNT(*) FROM WorkflowExecutions e {where}", filter, cancellationToken: ct));
        var runs = await db.QueryAsync<WorkflowExecution>(new CommandDefinition(
            $"SELECT e.*, w.Name AS WorkflowName FROM WorkflowExecutions e {where} {SortClause.Build(sort, descending, SortColumns, "e.Id DESC")} LIMIT @pageSize OFFSET @offset", filter, cancellationToken: ct));
        return ([.. runs], total);
    }

    public async Task<List<WorkflowExecution>> LatestPerWorkflowAsync(CancellationToken ct = default)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        return [.. await db.QueryAsync<WorkflowExecution>(new CommandDefinition(
            "SELECT * FROM WorkflowExecutions WHERE Id IN (SELECT MAX(Id) FROM WorkflowExecutions GROUP BY WorkflowId)", cancellationToken: ct))];
    }

    public async Task DeleteAsync(int id)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        await db.OpenAsync();
        await using var tx = await db.BeginTransactionAsync();
        await db.ExecuteAsync("DELETE FROM NodeRuns WHERE WorkflowExecutionId = @id; DELETE FROM WorkflowHolds WHERE WorkflowExecutionId = @id; DELETE FROM WorkflowExecutions WHERE Id = @id;", new { id }, tx);
        await tx.CommitAsync();
    }

    public async Task<List<WorkflowExecution>> ListAsync(int workflowId, int limit, CancellationToken ct = default)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        return [.. await db.QueryAsync<WorkflowExecution>(new CommandDefinition(
            "SELECT * FROM WorkflowExecutions WHERE WorkflowId = @workflowId ORDER BY Id DESC LIMIT @limit", new { workflowId, limit }, cancellationToken: ct))];
    }
}
