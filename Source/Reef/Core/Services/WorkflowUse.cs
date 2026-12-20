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

    public static async Task ValidateAsync(SqliteConnection db, SqliteTransaction tx, string json, CancellationToken ct)
    {
        const string sql = $"""
            WITH refs AS (
                SELECT node.value ->> '$.id' AS NodeId,
                       node.value ->> '$.config.ConnectionId' AS ConnectionId,
                       node.value ->> '$.config.DestinationId' AS DestinationId,
                       node.value ->> '$.config.EndpointId' AS EndpointId,
                       node.value ->> '$.config.TemplateId' AS TemplateId,
                       {AttachmentId} AS AttachmentId
                FROM json_each(@json, '$.nodes') node
            )
            SELECT NodeId, CASE
                WHEN ConnectionId > 0 AND NOT EXISTS (SELECT 1 FROM Connections WHERE Id = r.ConnectionId) THEN 'ConnectionId'
                WHEN DestinationId > 0 AND NOT EXISTS (SELECT 1 FROM Destinations WHERE Id = r.DestinationId) THEN 'DestinationId'
                WHEN EndpointId > 0 AND NOT EXISTS (SELECT 1 FROM DestinationEndpoints e WHERE e.Id = r.EndpointId AND e.DestinationId = r.DestinationId) THEN 'EndpointId'
                WHEN TemplateId > 0 AND NOT EXISTS (SELECT 1 FROM QueryTemplates WHERE Id = r.TemplateId) THEN 'TemplateId'
                WHEN typeof(AttachmentId) = 'integer' AND NOT EXISTS (SELECT 1 FROM QueryTemplates WHERE Id = r.AttachmentId) THEN 'EmailAttachmentConfig'
            END AS Field
            FROM refs r WHERE Field IS NOT NULL LIMIT 1
            """;
        var missing = await db.QuerySingleOrDefaultAsync<(string NodeId, string Field)>(new CommandDefinition(sql, new { json }, tx, cancellationToken: ct));
        if (missing.Field is not null)
            throw new NodeValidationException([new("Select an existing record for this step.", missing.NodeId, missing.Field)]);
    }

    public static async Task<bool> DeleteAsync(string connectionString, string table, int id, CancellationToken ct = default)
    {
        var (field, label) = table switch
        {
            "Connections" => ("ConnectionId", "connection"),
            "Destinations" => ("DestinationId", "destination"),
            "DestinationEndpoints" => ("EndpointId", "endpoint"),
            "QueryTemplates" => ("TemplateId", "template"),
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
