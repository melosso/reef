using Dapper;
using Microsoft.Data.Sqlite;
using Reef.Core.Workflows.Engine.Executors;
using Reef.Core.Workflows.Models;
using Reef.Core.Workflows;

namespace Reef.Legacy.Conversion;

public class WorkflowConversionService(LegacyProfileReader legacy, WorkflowService workflows, DatabaseConfig config)
{
    private readonly LegacyWorkflowBuilder _builder = new(legacy);

    public async Task<WorkflowConversion> ConvertExportAsync(int profileId, int? userId, CancellationToken ct = default)
    {
        var profile = (await legacy.ExportsAsync(profileId, ct)).FirstOrDefault() ?? throw new KeyNotFoundException("Profile not found");
        var (conversion, hashes) = await _builder.BuildAsync(profile, ct);
        var saved = await SaveAsync(conversion.Workflow, userId, ct, hashes);
        if (profile.DeltaSyncEnabled)
            await CopySmartSyncHistoryAsync(profileId, saved.Id!.Value, import: false, ct);
        return conversion with { Workflow = saved };
    }

    public async Task<WorkflowConversion> ConvertImportAsync(int importProfileId, int? userId, CancellationToken ct = default)
    {
        var profile = (await legacy.ImportsAsync(importProfileId, ct)).FirstOrDefault() ?? throw new KeyNotFoundException("Import profile not found");
        var (conversion, hashes) = await _builder.BuildAsync(profile, ct);
        var saved = await SaveAsync(conversion.Workflow, userId, ct, hashes);
        if (profile.DeltaSyncEnabled)
            await CopySmartSyncHistoryAsync(importProfileId, saved.Id!.Value, import: true, ct);
        return conversion with { Workflow = saved };
    }

    private async Task<WorkflowDocument> SaveAsync(WorkflowDocument workflow, int? userId, CancellationToken ct, IReadOnlyDictionary<string, string> hashes)
    {
        var taken = (await workflows.ListAsync(ct)).Select(w => w.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var name = workflow.Name;
        for (var copy = 2; taken.Contains(name); copy++)
            name = $"{workflow.Name} ({copy})";
        workflow.Name = name;
        var saved = await workflows.SaveAsync(null, workflow, userId, ct);
        foreach (var (nodeId, hash) in hashes)
            await workflows.SetWebhookTokenHashAsync(saved.Id!.Value, nodeId, hash, ct);
        return hashes.Count == 0 ? saved : await workflows.GetAsync(saved.Id!.Value, ct) ?? saved;
    }

    private async Task CopySmartSyncHistoryAsync(int profileId, int workflowId, bool import, CancellationToken ct)
    {
        var scope = DeltaSyncNodeExecutor.Scope(workflowId, "deltasync");
        var source = import
            ? "ImportDeltaSyncState WHERE ImportProfileId = @profileId"
            : "DeltaSyncState WHERE ProfileId = @profileId AND Scope IS NULL";
        await using var db = new SqliteConnection(config.ConnectionString);
        await db.ExecuteAsync(new CommandDefinition(
            $"""
            INSERT INTO DeltaSyncState (ProfileId, Scope, ReefId, RowHash, LastSeenExecutionId, FirstSeenAt, LastSeenAt, IsDeleted, DeletedAt)
            SELECT NULL, @scope, ReefId, RowHash, LastSeenExecutionId, FirstSeenAt, LastSeenAt, IsDeleted, DeletedAt FROM {source}
            """,
            new { profileId, scope }, cancellationToken: ct));
    }
}
