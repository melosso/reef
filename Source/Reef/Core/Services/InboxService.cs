using Dapper;
using Microsoft.Data.Sqlite;
using Reef.Core.Models;

namespace Reef.Core.Services;

public sealed class InboxService(DatabaseConfig config)
{
    private const string Counts = $"""
        SELECT
            (SELECT COUNT(*) FROM PendingEmailApprovals WHERE Status = 'Pending' AND {EmailApprovalService.OpenToRole})
              + (SELECT COUNT(*) FROM WorkflowHolds WHERE Status = 'Pending') AS Pending,
            (SELECT COUNT(*) FROM PendingEmailApprovals WHERE Status = 'Approved' AND {EmailApprovalService.OpenToRole}) AS Approved,
            (SELECT COUNT(*) FROM PendingEmailApprovals WHERE Status IN ('Sent', 'Failed', 'Rejected', 'Skipped') AND {EmailApprovalService.OpenToRole})
              + (SELECT COUNT(*) FROM WorkflowHolds WHERE Status <> 'Pending') AS History
        """;

    private const string Pending = $"""
        SELECT Id, CreatedAt AS At, 'email' AS Kind FROM PendingEmailApprovals WHERE Status = 'Pending' AND {EmailApprovalService.OpenToRole}
        UNION ALL
        SELECT Id, CreatedAt, 'step' FROM WorkflowHolds WHERE Status = 'Pending'
        """;

    private const string Approved = $"""
        SELECT Id, COALESCE(ApprovedAt, CreatedAt) AS At, 'email' AS Kind FROM PendingEmailApprovals WHERE Status = 'Approved' AND {EmailApprovalService.OpenToRole}
        """;

    // Separate status ranges let SQLite merge the existing indexes in date order
    private const string History = $"""
        SELECT Id, CreatedAt AS At, 'email' AS Kind FROM PendingEmailApprovals WHERE Status = 'Sent' AND {EmailApprovalService.OpenToRole}
        UNION ALL
        SELECT Id, CreatedAt, 'email' FROM PendingEmailApprovals WHERE Status = 'Failed' AND {EmailApprovalService.OpenToRole}
        UNION ALL
        SELECT Id, CreatedAt, 'email' FROM PendingEmailApprovals WHERE Status = 'Rejected' AND {EmailApprovalService.OpenToRole}
        UNION ALL
        SELECT Id, CreatedAt, 'email' FROM PendingEmailApprovals WHERE Status = 'Skipped' AND {EmailApprovalService.OpenToRole}
        UNION ALL
        SELECT Id, COALESCE(DecidedAt, CreatedAt), 'step' FROM WorkflowHolds WHERE Status <> 'Pending'
        """;

    public async Task<InboxPage> ListAsync(string tab, int page, int pageSize, string? role, CancellationToken ct)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        await db.OpenAsync(ct);
        using var tx = db.BeginTransaction(deferred: true);
        var counts = await db.QuerySingleAsync<InboxCounts>(new CommandDefinition(Counts, new { role }, transaction: tx, cancellationToken: ct));
        var (source, total) = tab switch
        {
            "history" => (History, counts.History),
            "approved" => (Approved, counts.Approved),
            _ => (Pending, counts.Pending)
        };
        var pages = Math.Max(1, (int)Math.Ceiling((double)total / pageSize));
        page = Math.Clamp(page, 1, pages);
        var sql = $"""
            WITH page AS MATERIALIZED (
                {source}
                ORDER BY At DESC, Id DESC, Kind
                LIMIT @pageSize OFFSET @offset
            )
            SELECT COALESCE(a.Guid, h.Guid) AS Guid, p.Kind, p.At, COALESCE(a.Status, h.Status) AS Status,
                COALESCE(w.Name, 'Deleted workflow') AS "From", a.Recipients,
                CASE WHEN h.Id IS NOT NULL THEN COALESCE(json_extract(h.RequestJson, '$.title'), json_extract(h.RequestJson, '$.Title'), h.StepName)
                     WHEN a.Subject = '[REDACTED]' THEN 'Redacted'
                     ELSE COALESCE(NULLIF(a.Subject, ''), 'No subject') END AS Title,
                CASE WHEN json_valid(a.AttachmentConfig) THEN
                    COALESCE(json_array_length(a.AttachmentConfig, '$.generatedAttachments'), json_array_length(a.AttachmentConfig, '$.GeneratedAttachments'), 0) > 0
                    OR (COALESCE(json_extract(a.AttachmentConfig, '$.enabled'), json_extract(a.AttachmentConfig, '$.Enabled'), 0)
                    AND COALESCE(json_extract(a.AttachmentConfig, '$.mode'), json_extract(a.AttachmentConfig, '$.Mode'), '') <> '')
                    ELSE 0 END AS Attachments
            FROM page p
            LEFT JOIN PendingEmailApprovals a ON p.Kind = 'email' AND a.Id = p.Id
            LEFT JOIN WorkflowHolds h ON p.Kind = 'step' AND h.Id = p.Id
            LEFT JOIN WorkflowExecutions e ON e.Id = COALESCE(a.WorkflowExecutionId, h.WorkflowExecutionId)
            LEFT JOIN Workflows w ON w.Id = e.WorkflowId
            ORDER BY p.At DESC, p.Id DESC, p.Kind
            """;
        var data = await db.QueryAsync<InboxEntry>(new CommandDefinition(sql, new { role, pageSize, offset = (page - 1) * pageSize }, tx, cancellationToken: ct));
        tx.Commit();
        return new InboxPage(data, counts, page, pageSize, pages);
    }
}
