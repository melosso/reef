using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Channels;
using Dapper;
using Microsoft.Data.Sqlite;
using Reef.Core.Services;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Triggers;

// Saved requests are run rows with trigger json
public sealed class TriggerDeliveryStore(DatabaseConfig config, EncryptionService encryption)
{
    private const string Columns = "Id, WorkflowId, TriggerNodeId, TriggerJson, TriggerPayload";
    private const string Status = "json_extract(TriggerJson, '$.status')";
    private static readonly TimeSpan LongestBackoff = TimeSpan.FromHours(1);
    private readonly Channel<bool> _arrivals = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    public ChannelReader<bool> Arrivals => _arrivals.Reader;

    // Returns the newest saved request for a known key
    public async Task<(TriggerDelivery Delivery, bool IsNew)> AddAsync(TriggerDelivery delivery, TriggerRequest request, CancellationToken ct)
    {
        delivery.BodyHash = Hash(request.Body);
        delivery.Size = request.Body.Length;
        delivery.Payload = encryption.Encrypt(JsonSerializer.Serialize(request, JsonSerializerOptions.Web));
        await using var db = new SqliteConnection(config.ConnectionString);
        await db.OpenAsync(ct);
        // The write lock keeps a key unique
        await using var tx = db.BeginTransaction();
        if (delivery.DeliveryKey is not null && await db.QueryFirstOrDefaultAsync<Row>(new CommandDefinition($"""
            SELECT {Columns} FROM WorkflowExecutions
            WHERE TriggerJson IS NOT NULL AND WorkflowId = @WorkflowId AND TriggerNodeId = @NodeId AND json_extract(TriggerJson, '$.deliveryKey') = @DeliveryKey
            ORDER BY Id DESC LIMIT 1
            """, delivery, tx, cancellationToken: ct)) is { } known)
            return (Read(known), false);
        await InsertAsync(db, tx, delivery);
        await tx.CommitAsync(ct);
        Wake();
        return (delivery, true);
    }

    public static string Hash(byte[] body) => Convert.ToHexStringLower(SHA256.HashData(body));

    public TriggerRequest Request(TriggerDelivery delivery) =>
        JsonSerializer.Deserialize<TriggerRequest>(encryption.Decrypt(delivery.Payload), JsonSerializerOptions.Web) ?? throw new InvalidDataException("The saved request is empty");

    public async Task<TriggerDelivery?> GetAsync(int id, CancellationToken ct)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        return await db.QuerySingleOrDefaultAsync<Row>(new CommandDefinition(
            $"SELECT {Columns} FROM WorkflowExecutions WHERE Id = @id AND TriggerJson IS NOT NULL", new { id }, cancellationToken: ct)) is { } row ? Read(row) : null;
    }

    public async Task<int> CountAsync(int workflowId, string nodeId, string status, CancellationToken ct)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        return await db.ExecuteScalarAsync<int>(new CommandDefinition(
            $"SELECT COUNT(*) FROM WorkflowExecutions WHERE TriggerJson IS NOT NULL AND {Status} = @status AND WorkflowId = @workflowId AND TriggerNodeId = @nodeId",
            new { workflowId, nodeId, status }, cancellationToken: ct));
    }

    public async Task<string> RunStatusAsync(int id, CancellationToken ct)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        return await db.QuerySingleAsync<string>(new CommandDefinition("SELECT Status FROM WorkflowExecutions WHERE Id = @id", new { id }, cancellationToken: ct));
    }

    // shortcut: one delivery per trigger at a time, add slots when one trigger needs more
    public async Task<TriggerDelivery?> ClaimAsync(DateTime now, CancellationToken ct)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        return await db.QueryFirstOrDefaultAsync<Row>(new CommandDefinition($"""
            UPDATE WorkflowExecutions SET TriggerJson = json_set(TriggerJson, '$.status', 'Running', '$.attempts', json_extract(TriggerJson, '$.attempts') + 1) WHERE Id = (
                SELECT d.Id FROM WorkflowExecutions d
                WHERE d.TriggerJson IS NOT NULL AND json_extract(d.TriggerJson, '$.status') = 'Pending' AND julianday(json_extract(d.TriggerJson, '$.nextAttemptAt')) <= julianday(@now)
                AND NOT EXISTS (
                    SELECT 1 FROM WorkflowExecutions o WHERE o.TriggerJson IS NOT NULL AND json_extract(o.TriggerJson, '$.status') = 'Running'
                    AND o.WorkflowId = d.WorkflowId AND o.TriggerNodeId = d.TriggerNodeId)
                AND NOT EXISTS (
                    SELECT 1 FROM WorkflowExecutions o WHERE o.TriggerJson IS NOT NULL AND json_extract(o.TriggerJson, '$.status') = 'Pending'
                    AND o.WorkflowId = d.WorkflowId AND o.TriggerNodeId = d.TriggerNodeId
                    AND json_extract(o.TriggerJson, '$.orderKey') = json_extract(d.TriggerJson, '$.orderKey')
                    AND json_extract(o.TriggerJson, '$.deliveryId') < json_extract(d.TriggerJson, '$.deliveryId'))
                ORDER BY json_extract(d.TriggerJson, '$.deliveryId') LIMIT 1)
            RETURNING {Columns}
            """, new { now }, cancellationToken: ct)) is { } row ? Read(row) : null;
    }

    // Adds one more run for a finished request
    public async Task<TriggerDelivery?> RestartAsync(TriggerDelivery delivery, bool failedOnly, bool queue, CancellationToken ct)
    {
        if (failedOnly && delivery.Status is not (TriggerDeliveryStatus.Failed or TriggerDeliveryStatus.Retried))
            return null;
        await using var db = new SqliteConnection(config.ConnectionString);
        await db.OpenAsync(ct);
        await using var tx = db.BeginTransaction();
        if (await db.ExecuteScalarAsync<bool>(new CommandDefinition($"""
            SELECT EXISTS (SELECT 1 FROM WorkflowExecutions WHERE TriggerJson IS NOT NULL AND {Status} IN ('Pending', 'Running')
            AND WorkflowId = @WorkflowId AND TriggerNodeId = @NodeId AND json_extract(TriggerJson, '$.deliveryId') = @DeliveryId)
            """, delivery, tx, cancellationToken: ct)))
            return null;
        await db.ExecuteAsync(new CommandDefinition($"""
            UPDATE WorkflowExecutions SET TriggerJson = json_set(TriggerJson, '$.status', 'Retried') WHERE TriggerJson IS NOT NULL AND {Status} = 'Failed'
            AND WorkflowId = @WorkflowId AND TriggerNodeId = @NodeId AND json_extract(TriggerJson, '$.deliveryId') = @DeliveryId
            """, delivery, tx, cancellationToken: ct));
        var next = Next(delivery, DateTime.UtcNow);
        next.MaxAttempts = Math.Max(delivery.MaxAttempts, delivery.Attempts + 1);
        if (!queue)
        {
            next.Status = TriggerDeliveryStatus.Running;
            next.Attempts++;
        }
        await InsertAsync(db, tx, next);
        await tx.CommitAsync(ct);
        Wake();
        return next;
    }

    public async Task PostponeAsync(TriggerDelivery delivery, TimeSpan wait)
    {
        delivery.Status = TriggerDeliveryStatus.Pending;
        delivery.Attempts--;
        delivery.NextAttemptAt = DateTime.UtcNow + wait;
        await using var db = new SqliteConnection(config.ConnectionString);
        await db.ExecuteAsync("UPDATE WorkflowExecutions SET TriggerJson = @json WHERE Id = @Id", new { delivery.Id, json = Json(delivery) });
    }

    // A failed request gets a new run while attempts remain
    public async Task<string> FinishAsync(TriggerDelivery delivery, string? error, bool canRetry = true, int backoffSeconds = 0)
    {
        delivery.Status = error is null ? TriggerDeliveryStatus.Done : canRetry && delivery.Attempts < delivery.MaxAttempts ? TriggerDeliveryStatus.Retried : TriggerDeliveryStatus.Failed;
        await using var db = new SqliteConnection(config.ConnectionString);
        await db.OpenAsync();
        await using var tx = db.BeginTransaction();
        await db.ExecuteAsync("UPDATE WorkflowExecutions SET TriggerJson = @json WHERE Id = @Id", new { delivery.Id, json = Json(delivery) }, tx);
        if (error is not null)
            await db.ExecuteAsync("UPDATE WorkflowExecutions SET Status = 'Failed', CompletedAt = @now, ErrorMessage = @error WHERE Id = @Id AND Status IN ('Queued', 'Running')",
                new { delivery.Id, error, now = DateTime.UtcNow }, tx);
        if (delivery.Status == TriggerDeliveryStatus.Retried)
        {
            var wait = Math.Min(backoffSeconds * Math.Pow(2, Math.Max(0, delivery.Attempts - 1)), LongestBackoff.TotalSeconds);
            await InsertAsync(db, tx, Next(delivery, DateTime.UtcNow.AddSeconds(wait)));
        }
        await tx.CommitAsync();
        Wake();
        return delivery.Status;
    }

    public async Task ResetInterruptedAsync()
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        foreach (var row in await db.QueryAsync<Row>($"SELECT {Columns} FROM WorkflowExecutions WHERE TriggerJson IS NOT NULL AND {Status} = 'Running'"))
            await FinishAsync(Read(row), "Interrupted by restart");
        Wake();
    }

    // shortcut: each attempt has its own copy of the request, share one copy when large bodies fail often
    private static TriggerDelivery Next(TriggerDelivery delivery, DateTime at)
    {
        var next = JsonSerializer.Deserialize<TriggerDelivery>(Json(delivery), JsonSerializerOptions.Web)!;
        (next.WorkflowId, next.NodeId, next.Payload) = (delivery.WorkflowId, delivery.NodeId, delivery.Payload);
        (next.Status, next.NextAttemptAt) = (TriggerDeliveryStatus.Pending, at);
        return next;
    }

    private static async Task InsertAsync(SqliteConnection db, SqliteTransaction tx, TriggerDelivery delivery)
    {
        delivery.Id = await db.ExecuteScalarAsync<int>("""
            INSERT INTO WorkflowExecutions (WorkflowId, WorkflowVersion, TriggerNodeId, Status, StartedAt)
            VALUES (@WorkflowId, COALESCE((SELECT Version FROM Workflows WHERE Id = @WorkflowId), 0), @NodeId, @status, @now) RETURNING Id
            """, new { delivery.WorkflowId, delivery.NodeId, now = DateTime.UtcNow, status = delivery.Status == TriggerDeliveryStatus.Pending ? WorkflowRunStatus.Queued : WorkflowRunStatus.Running }, tx);
        if (delivery.DeliveryId == 0)
            delivery.DeliveryId = delivery.Id;
        await db.ExecuteAsync("UPDATE WorkflowExecutions SET TriggerJson = @json, TriggerPayload = @Payload WHERE Id = @Id", new { delivery.Id, delivery.Payload, json = Json(delivery) }, tx);
    }

    private static string Json(TriggerDelivery delivery) => JsonSerializer.Serialize(delivery, JsonSerializerOptions.Web);

    private static TriggerDelivery Read(Row row)
    {
        var delivery = JsonSerializer.Deserialize<TriggerDelivery>(row.TriggerJson, JsonSerializerOptions.Web)!;
        (delivery.Id, delivery.WorkflowId, delivery.NodeId, delivery.Payload) = ((int)row.Id, (int)row.WorkflowId, row.TriggerNodeId, row.TriggerPayload);
        return delivery;
    }

    private void Wake() => _arrivals.Writer.TryWrite(true);

    private sealed record Row(long Id, long WorkflowId, string TriggerNodeId, string TriggerJson, string TriggerPayload);
}
