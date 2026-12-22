using Dapper;
using Microsoft.Data.Sqlite;
using Reef.Core.Nodes.Exceptions;

namespace Reef.Core.Services;

internal static class WorkflowUse
{
    private const string AttachmentId = """
        CASE WHEN json_valid(node.value ->> '$.config.EmailAttachmentConfig')
             THEN json_extract(node.value ->> '$.config.EmailAttachmentConfig', '$.DocumentTemplate.TemplateId')
        END
        """;

    private const string References = $"""
        WITH refs AS (
            SELECT node.value ->> '$.id' AS NodeId,
                   node.value ->> '$.config.ConnectionId' AS ConnectionId,
                   node.value ->> '$.config.DestinationId' AS DestinationId,
                   node.value ->> '$.config.EndpointId' AS EndpointId,
                   node.value ->> '$.config.TemplateId' AS TemplateId,
                   node.value ->> '$.config.SecretId' AS SecretId,
                   {AttachmentId} AS AttachmentId
            FROM json_each(@json, '$.nodes') node
        )
        """;

    public static async Task ValidateAsync(SqliteConnection db, SqliteTransaction tx, string json, CancellationToken ct)
    {
        if ((await MissingAsync(db, tx, json, ct)).FirstOrDefault() is { Field: not null } missing)
            throw new NodeValidationException([new("Select an existing record for this step.", missing.NodeId, missing.Field)]);
    }

    public static async Task<List<(string NodeId, string Field)>> MissingAsync(SqliteConnection db, SqliteTransaction? tx, string json, CancellationToken ct)
    {
        const string sql = $"""
            {References}
            SELECT NodeId, 'ConnectionId' AS Field FROM refs r WHERE ConnectionId > 0 AND NOT EXISTS (SELECT 1 FROM Connections WHERE Id = r.ConnectionId)
            UNION ALL SELECT NodeId, 'DestinationId' FROM refs r WHERE DestinationId > 0 AND NOT EXISTS (SELECT 1 FROM Destinations WHERE Id = r.DestinationId)
            UNION ALL SELECT NodeId, 'EndpointId' FROM refs r WHERE EndpointId > 0 AND NOT EXISTS (SELECT 1 FROM DestinationEndpoints e WHERE e.Id = r.EndpointId AND e.DestinationId = r.DestinationId)
            UNION ALL SELECT NodeId, 'TemplateId' FROM refs r WHERE TemplateId > 0 AND NOT EXISTS (SELECT 1 FROM QueryTemplates WHERE Id = r.TemplateId)
            UNION ALL SELECT NodeId, 'SecretId' FROM refs r WHERE SecretId > 0 AND NOT EXISTS (SELECT 1 FROM Secrets WHERE Id = r.SecretId)
            UNION ALL SELECT NodeId, 'EmailAttachmentConfig' FROM refs r WHERE typeof(AttachmentId) = 'integer' AND NOT EXISTS (SELECT 1 FROM QueryTemplates WHERE Id = r.AttachmentId)
            """;
        return [.. await db.QueryAsync<(string NodeId, string Field)>(new CommandDefinition(sql, new { json }, tx, cancellationToken: ct))];
    }

    public static async Task<List<(string NodeId, string Field)>> TurnedOffAsync(SqliteConnection db, string json, CancellationToken ct)
    {
        const string sql = $"""
            {References}
            SELECT NodeId, 'ConnectionId' AS Field FROM refs r JOIN Connections c ON c.Id = r.ConnectionId WHERE c.IsActive = 0
            UNION ALL SELECT NodeId, 'DestinationId' FROM refs r JOIN Destinations d ON d.Id = r.DestinationId WHERE d.IsActive = 0
            UNION ALL SELECT NodeId, 'TemplateId' FROM refs r JOIN QueryTemplates t ON t.Id = r.TemplateId WHERE t.IsActive = 0
            """;
        return [.. await db.QueryAsync<(string NodeId, string Field)>(new CommandDefinition(sql, new { json }, cancellationToken: ct))];
    }

    public static async Task<bool> DeleteAsync(string connectionString, string table, int id, CancellationToken ct = default)
    {
        var (field, label) = table switch
        {
            "Connections" => ("ConnectionId", "connection"),
            "Destinations" => ("DestinationId", "destination"),
            "DestinationEndpoints" => ("EndpointId", "endpoint"),
            "QueryTemplates" => ("TemplateId", "template"),
            "Secrets" => ("SecretId", "secret"),
            _ => throw new ArgumentOutOfRangeException(nameof(table))
        };
        const string usage = $"""
            SELECT EXISTS (
                SELECT 1 FROM Workflows w, json_each(w.DocumentJson, '$.nodes') node
                WHERE json_extract(node.value, @path) = @id
                   OR (@attachment AND {AttachmentId} = @id)
            )
            """;
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(ct);
        using var tx = db.BeginTransaction();
        var args = new { id, path = $"$.config.{field}", attachment = table == "QueryTemplates" };
        if (await db.ExecuteScalarAsync<bool>(new CommandDefinition(usage, args, tx, cancellationToken: ct)))
            throw new InvalidOperationException($"Cannot delete this {label} while a workflow uses it.");

        var deleted = await db.ExecuteAsync(new CommandDefinition($"DELETE FROM {table} WHERE Id = @id", new { id }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);
        return deleted > 0;
    }
}
