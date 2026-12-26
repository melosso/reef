using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Channels;
using Dapper;
using Microsoft.Data.Sqlite;
using Reef.Core.Services;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Triggers;

public sealed class TriggerDeliveryStore(DatabaseConfig config, EncryptionService encryption)
{
    // Finished deliveries last as long as their runs
    public const string DeleteOrphansSql = " DELETE FROM TriggerDeliveries WHERE Status IN ('Done', 'Failed') AND Id NOT IN (SELECT TriggerDeliveryId FROM WorkflowExecutions WHERE TriggerDeliveryId IS NOT NULL);";
    private static readonly TimeSpan LongestBackoff = TimeSpan.FromHours(1);
    private readonly Channel<bool> _arrivals = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    public ChannelReader<bool> Arrivals => _arrivals.Reader;

    // Returns the stored delivery for a known key
    public async Task<(TriggerDelivery Delivery, bool IsNew)> AddAsync(TriggerDelivery delivery, TriggerRequest request, CancellationToken ct)
    {
        delivery.BodyHash = Hash(request.Body);
        delivery.Size = request.Body.Length;
        delivery.Payload = encryption.Encrypt(JsonSerializer.Serialize(request, JsonSerializerOptions.Web));
        await using var db = new SqliteConnection(config.ConnectionString);
        var id = await db.ExecuteScalarAsync<int?>(new CommandDefinition("""
            INSERT INTO TriggerDeliveries (WorkflowId, NodeId, DeliveryKey, OrderKey, Payload, BodyHash, Size, Status, Attempts, MaxAttempts, NextAttemptAt, ReceivedAt)
            VALUES (@WorkflowId, @NodeId, @DeliveryKey, @OrderKey, @Payload, @BodyHash, @Size, @Status, @Attempts, @MaxAttempts, @NextAttemptAt, @ReceivedAt)
            ON CONFLICT DO NOTHING RETURNING Id
            """, delivery, cancellationToken: ct));
        if (id is null)
            return (await db.QuerySingleAsync<TriggerDelivery>(new CommandDefinition(
                "SELECT * FROM TriggerDeliveries WHERE WorkflowId = @WorkflowId AND NodeId = @NodeId AND DeliveryKey = @DeliveryKey", delivery, cancellationToken: ct)), false);
        delivery.Id = id.Value;
        Wake();
        return (delivery, true);
    }

    public static string Hash(byte[] body) => Convert.ToHexStringLower(SHA256.HashData(body));

    public TriggerRequest Request(TriggerDelivery delivery) =>
        JsonSerializer.Deserialize<TriggerRequest>(encryption.Decrypt(delivery.Payload), JsonSerializerOptions.Web) ?? throw new InvalidDataException("The saved request is empty");

    public async Task<TriggerDelivery?> GetAsync(int id, CancellationToken ct)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        return await db.QuerySingleOrDefaultAsync<TriggerDelivery>(new CommandDefinition("SELECT * FROM TriggerDeliveries WHERE Id = @id", new { id }, cancellationToken: ct));
    }

    public async Task<int> CountAsync(int workflowId, string nodeId, string status, CancellationToken ct)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        return await db.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM TriggerDeliveries WHERE Status = @status AND WorkflowId = @workflowId AND NodeId = @nodeId", new { workflowId, nodeId, status }, cancellationToken: ct));
    }

    public async Task<(int Id, string Status)?> LatestRunAsync(int id, CancellationToken ct)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        return await db.QueryFirstOrDefaultAsync<(int, string)?>(new CommandDefinition(
            "SELECT Id, Status FROM WorkflowExecutions WHERE TriggerDeliveryId = @id ORDER BY Id DESC LIMIT 1", new { id }, cancellationToken: ct));
    }

    // shortcut: one delivery per trigger at a time, add slots when one trigger needs more
    public async Task<TriggerDelivery?> ClaimAsync(DateTime now, CancellationToken ct)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        return await db.QueryFirstOrDefaultAsync<TriggerDelivery>(new CommandDefinition("""
            UPDATE TriggerDeliveries SET Status = 'Running', Attempts = Attempts + 1 WHERE Id = (
                SELECT d.Id FROM TriggerDeliveries d
                WHERE d.Status = 'Pending' AND d.NextAttemptAt <= @now AND NOT EXISTS (
                    SELECT 1 FROM TriggerDeliveries o WHERE o.WorkflowId = d.WorkflowId AND o.NodeId = d.NodeId
                    AND (o.Status = 'Running' OR o.Status = 'Pending' AND o.OrderKey = d.OrderKey AND o.Id < d.Id))
                ORDER BY d.Id LIMIT 1)
            RETURNING *
            """, new { now }, cancellationToken: ct));
    }

    // Takes a finished delivery for one more run
    public async Task<bool> RestartAsync(TriggerDelivery delivery, bool failedOnly, bool queue, CancellationToken ct)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        var changed = await db.ExecuteAsync(new CommandDefinition($"""
            UPDATE TriggerDeliveries SET ErrorMessage = NULL, NextAttemptAt = @now, MaxAttempts = MAX(MaxAttempts, Attempts + 1),
                {(queue ? "Status = 'Pending'" : "Status = 'Running', Attempts = Attempts + 1")}
            WHERE Id = @Id AND Status IN ('Failed'{(failedOnly ? "" : ", 'Done'")})
            """, new { delivery.Id, now = DateTime.UtcNow }, cancellationToken: ct)) == 1;
        if (changed)
            Wake();
        return changed;
    }

    public async Task PostponeAsync(TriggerDelivery delivery, TimeSpan wait)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        await db.ExecuteAsync("UPDATE TriggerDeliveries SET Status = 'Pending', Attempts = Attempts - 1, NextAttemptAt = @next WHERE Id = @Id", new { delivery.Id, next = DateTime.UtcNow + wait });
    }

    // A failed delivery waits for its next attempt while attempts remain
    public async Task<string> FinishAsync(int id, string? error, bool canRetry = true, int backoffSeconds = 0)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        var (attempts, max) = await db.QuerySingleOrDefaultAsync<(int, int)>("SELECT Attempts, MaxAttempts FROM TriggerDeliveries WHERE Id = @id", new { id });
        var status = error is null ? TriggerDeliveryStatus.Done : canRetry && attempts < max ? TriggerDeliveryStatus.Pending : TriggerDeliveryStatus.Failed;
        var wait = Math.Min(backoffSeconds * Math.Pow(2, Math.Max(0, attempts - 1)), LongestBackoff.TotalSeconds);
        await db.ExecuteAsync("UPDATE TriggerDeliveries SET Status = @status, ErrorMessage = @error, NextAttemptAt = @next WHERE Id = @id",
            new { id, status, error, next = DateTime.UtcNow.AddSeconds(wait) });
        Wake();
        return status;
    }

    public async Task ResetInterruptedAsync()
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        await db.ExecuteAsync("""
            UPDATE TriggerDeliveries SET Status = CASE WHEN Attempts < MaxAttempts THEN 'Pending' ELSE 'Failed' END, ErrorMessage = 'Interrupted by restart', NextAttemptAt = @now
            WHERE Status = 'Running'
            """, new { now = DateTime.UtcNow });
        Wake();
    }

    private void Wake() => _arrivals.Writer.TryWrite(true);
}
