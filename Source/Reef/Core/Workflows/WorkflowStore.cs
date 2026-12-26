using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dapper;
using Microsoft.Data.Sqlite;
using Reef.Core.Services;
using Reef.Core.Workflows.Engine;
using Reef.Core.Workflows.Exceptions;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows;

public sealed class WorkflowStore(DatabaseConfig config)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    };

    internal async Task<List<WorkflowDocument>> ListAsync(CancellationToken ct = default)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        var rows = await db.QueryAsync<WorkflowRow>(new CommandDefinition("SELECT Id, Name, Version, DocumentJson, UpdatedAt FROM Workflows ORDER BY Name", cancellationToken: ct));
        return [.. rows.Select(ToDocument)];
    }

    internal async Task<WorkflowDocument?> GetAsync(int id, CancellationToken ct = default)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        return await ReadAsync(db, id, null, ct);
    }

    private static async Task<WorkflowDocument?> ReadAsync(SqliteConnection db, int id, SqliteTransaction? tx, CancellationToken ct)
    {
        var row = await db.QuerySingleOrDefaultAsync<WorkflowRow>(new CommandDefinition(
            "SELECT Id, Name, Version, DocumentJson, UpdatedAt FROM Workflows WHERE Id = @id", new { id }, tx, cancellationToken: ct));
        return row is null ? null : ToDocument(row);
    }

    internal async Task<WorkflowDocument> WriteAsync(int? id, WorkflowDocument document, int? userId, CancellationToken ct, bool validateReferences = true)
    {
        var json = JsonSerializer.Serialize(WorkflowPayload.From(document), Json);
        var values = new
        {
            id,
            Name = document.Name.Trim(),
            DocumentJson = json,
            document.Version,
            userId,
            Hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))),
            Now = DateTime.UtcNow.ToString("O")
        };
        var sql = id is null
            ? """
              INSERT INTO Workflows (Name, DocumentJson, Version, Hash, CreatedAt, UpdatedAt, CreatedBy)
              VALUES (@Name, @DocumentJson, 1, @Hash, @Now, @Now, @userId)
              RETURNING Id, Name, Version, DocumentJson, UpdatedAt
              """
            : """
              UPDATE Workflows SET Name = @Name, DocumentJson = @DocumentJson, Hash = @Hash, UpdatedAt = @Now,
                  Version = Version + CASE WHEN DocumentJson = @DocumentJson AND Name COLLATE BINARY = @Name THEN 0 ELSE 1 END
              WHERE Id = @id AND Version = @Version
              RETURNING Id, Name, Version, DocumentJson, UpdatedAt
              """;
        await using var db = new SqliteConnection(config.ConnectionString);
        await db.OpenAsync(ct);
        using var tx = db.BeginTransaction();
        if (validateReferences)
            await WorkflowUse.ValidateAsync(db, tx, json, ct);
        var row = await db.QuerySingleOrDefaultAsync<WorkflowRow>(new CommandDefinition(sql, values, tx, cancellationToken: ct));
        var saved = row is null ? throw new WorkflowConflictException() : ToDocument(row);
        await tx.CommitAsync(ct);
        return saved;
    }

    internal async Task<bool> DeleteAsync(int id, CancellationToken ct)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        await db.OpenAsync(ct);
        using var tx = db.BeginTransaction();
        if (await ReadAsync(db, id, tx, ct) is null)
            return false;
        await db.ExecuteAsync(new CommandDefinition("""
            DELETE FROM NodeRuns WHERE WorkflowExecutionId IN (SELECT Id FROM WorkflowExecutions WHERE WorkflowId = @id);
            DELETE FROM WorkflowExecutions WHERE WorkflowId = @id;
            DELETE FROM TriggerDeliveries WHERE WorkflowId = @id;
            DELETE FROM DeltaSyncState WHERE Scope LIKE 'workflow:' || @id || ':%';
            DELETE FROM Workflows WHERE Id = @id;
            """, new { id }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);
        return true;
    }

    private static WorkflowDocument ToDocument(WorkflowRow row)
    {
        WorkflowPayload? graph;
        try
        {
            graph = JsonSerializer.Deserialize<WorkflowPayload>(row.DocumentJson, Json);
        }
        catch (JsonException)
        {
            throw new WorkflowSchemaException();
        }
        if (graph is not { SchemaVersion: WorkflowPayload.CurrentSchema } ||
            graph.Nodes.Exists(n => n is null) || graph.Edges.Exists(e => e is null) || graph.Notes.Exists(n => n is null))
            throw new WorkflowSchemaException();
        StepErrors.Upgrade(graph.Nodes);
        FetchPagination.Upgrade(graph.Nodes);
        return new WorkflowDocument
        {
            Id = checked((int)row.Id),
            Name = row.Name,
            Version = checked((int)row.Version),
            UpdatedAt = DateTime.Parse(row.UpdatedAt, null, System.Globalization.DateTimeStyles.RoundtripKind),
            Nodes = graph.Nodes,
            Edges = graph.Edges,
            Notes = graph.Notes,
            Active = graph.Active,
            MaxPasses = graph.MaxPasses
        };
    }
}
