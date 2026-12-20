using Dapper;
using Microsoft.Data.Sqlite;
using Reef.Core.Models;
using Reef.Legacy.Import.Exceptions;

namespace Reef.Legacy.Import;

internal static class LegacyReferences
{
    public static async Task CheckAsync(SqliteConnection db, CancellationToken ct)
    {
        const string missing = """
            SELECT EXISTS (
                SELECT 1 FROM Profiles p WHERE p.EmailTemplateId IS NOT NULL AND NOT EXISTS
                    (SELECT 1 FROM temp.ImportIds WHERE Kind = 'QueryTemplates' AND LegacyId = p.EmailTemplateId)
                UNION ALL
                SELECT 1 FROM ImportProfiles p WHERE p.SourceDestinationId IS NOT NULL AND NOT EXISTS
                    (SELECT 1 FROM temp.ImportIds WHERE Kind = 'Destinations' AND LegacyId = p.SourceDestinationId)
                UNION ALL
                SELECT 1 FROM Profiles p WHERE p.OutputDestinationEndpointId IS NOT NULL AND NOT EXISTS
                    (SELECT 1 FROM DestinationEndpoints e WHERE e.Id = p.OutputDestinationEndpointId AND e.DestinationId = p.OutputDestinationId)
                UNION ALL
                SELECT 1 FROM ImportOutputTargets t WHERE t.DestinationEndpointId IS NOT NULL AND NOT EXISTS
                    (SELECT 1 FROM DestinationEndpoints e WHERE e.Id = t.DestinationEndpointId AND e.DestinationId = t.DestinationId)
                UNION ALL
                SELECT 1 FROM ImportDeltaSyncState s WHERE NOT EXISTS
                    (SELECT 1 FROM ImportProfileExecutions e WHERE e.Id = s.LastSeenExecutionId AND e.ImportProfileId = s.ImportProfileId)
                UNION ALL
                SELECT 1 FROM DeltaSyncState s JOIN ProfileExecutions e ON e.Id = s.LastSeenExecutionId WHERE e.ProfileId <> s.ProfileId
                UNION ALL
                SELECT 1 FROM PendingEmailApprovals a JOIN ProfileExecutions e ON e.Id = a.ProfileExecutionId WHERE e.ProfileId <> a.ProfileId
            )
            """;
        if (await db.ExecuteScalarAsync<bool>(new CommandDefinition(missing, cancellationToken: ct)))
            throw new ImportCheckException("A profile, endpoint, approval or Smart Sync record has an unresolved reference.");

        const string unsupportedTriggers = """
            SELECT EXISTS (
                SELECT 1 FROM Jobs
                WHERE (Type = @profileExecution AND (
                    (ProfileId IS NULL) = (ImportProfileId IS NULL) OR trim(DependsOnJobIds) <> ''
                )) OR (Type <> @profileExecution AND (ProfileId IS NOT NULL OR ImportProfileId IS NOT NULL))
                UNION ALL
                SELECT 1 FROM WebhookTriggers
                WHERE JobId IS NOT NULL OR (ProfileId IS NULL) = (ImportProfileId IS NULL)
            )
            """;
        var parameters = new { profileExecution = JobType.ProfileExecution };
        if (await db.ExecuteScalarAsync<bool>(new CommandDefinition(unsupportedTriggers, parameters, cancellationToken: ct)))
            throw new ImportCheckException("A job or webhook needs manual review. Check profile ownership and job dependencies.");
    }
}
