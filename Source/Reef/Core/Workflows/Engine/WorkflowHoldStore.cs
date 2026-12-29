using Dapper;
using Microsoft.Data.Sqlite;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Engine;

public class WorkflowHoldStore(DatabaseConfig config)
{
    private const string Summary = """
        SELECT h.Id, h.Guid, h.WorkflowExecutionId, e.WorkflowId, w.Name AS WorkflowName, h.NodeId, h.StepName, h.RowCount, h.RequestJson, h.Status, h.CreatedAt, h.DecidedBy, h.DecidedAt
        FROM WorkflowHolds h JOIN WorkflowExecutions e ON e.Id = h.WorkflowExecutionId LEFT JOIN Workflows w ON w.Id = e.WorkflowId
        """;

    public async Task CreateAsync(WorkflowHold hold)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        hold.Id = await db.ExecuteScalarAsync<int>("""
            INSERT INTO WorkflowHolds (Guid, WorkflowExecutionId, NodeId, StepName, RowCount, RequestJson, Payload, Status, CreatedAt)
            VALUES (@Guid, @WorkflowExecutionId, @NodeId, @StepName, @RowCount, @RequestJson, @Payload, @Status, @CreatedAt) RETURNING Id
            """, hold);
    }

    public async Task<List<WorkflowHold>> ListAsync(string? status, CancellationToken ct)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        return [.. await db.QueryAsync<WorkflowHold>(new CommandDefinition(
            $"{Summary} WHERE @status IS NULL OR h.Status = @status ORDER BY h.Id DESC LIMIT 500", new { status }, cancellationToken: ct))];
    }

    public async Task<WorkflowHold?> GetAsync(string guid, CancellationToken ct)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        return await db.QuerySingleOrDefaultAsync<WorkflowHold>(new CommandDefinition(
            $"SELECT h.Payload, s.* FROM ({Summary} WHERE h.Guid = @guid) s JOIN WorkflowHolds h ON h.Id = s.Id", new { guid }, cancellationToken: ct));
    }

    public async Task<int> CountAsync(CancellationToken ct)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        return await db.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM WorkflowHolds WHERE Status = @status", new { status = WorkflowHoldStatus.Pending }, cancellationToken: ct));
    }

    // Only the first decision wins, so two approvers cannot resume one run twice
    public async Task<bool> DecideAsync(string guid, string status, string decidedBy)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        return await db.ExecuteAsync(
            "UPDATE WorkflowHolds SET Status = @status, DecidedBy = @decidedBy, DecidedAt = @now WHERE Guid = @guid AND Status = @pending",
            new { guid, status, decidedBy, now = DateTime.UtcNow, pending = WorkflowHoldStatus.Pending }) == 1;
    }

    // The payload stays until the run ends, so a restart can still read which rows it saved
    public async Task ClearAsync(string guid)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        await db.ExecuteAsync("UPDATE WorkflowHolds SET Payload = '' WHERE Guid = @guid", new { guid });
    }

    public async Task<List<WorkflowHold>> InterruptedAsync()
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        return [.. await db.QueryAsync<WorkflowHold>("SELECT Guid, Payload FROM WorkflowHolds WHERE Status <> @pending AND Payload <> ''", new { pending = WorkflowHoldStatus.Pending })];
    }
}
