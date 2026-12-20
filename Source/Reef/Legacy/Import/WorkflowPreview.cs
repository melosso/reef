using System.Text.Json;
using Reef.Core.Workflows;
using Reef.Core.Workflows.Catalogs;
using Reef.Legacy.Models;
using Reef.Legacy.Conversion;
using Reef.Legacy.Import.Exceptions;

namespace Reef.Legacy.Import;

internal sealed class WorkflowPreview(LegacyProfileReader reader, LegacyCredentials credentials)
{
    public async Task<int> CheckAsync(CancellationToken ct)
    {
        var builder = new LegacyWorkflowBuilder(reader);
        var exports = await reader.ExportsAsync(ct: ct);
        var imports = await reader.ImportsAsync(ct: ct);
        try
        {
            await reader.CheckSyncOwnersAsync(exports.Where(p => p.DeltaSyncEnabled).Select(p => p.Id),
                imports.Where(p => p.DeltaSyncEnabled).Select(p => p.Id), ct);
        }
        catch (InvalidOperationException)
        {
            throw new ImportCheckException("Smart Sync history has no matching enabled step.");
        }

        foreach (var profile in exports)
        {
            CheckSchedule(profile.ScheduleType);
            credentials.CheckJson(profile.OutputDestinationConfig);
            credentials.CheckJson(profile.TransformationOptionsJson);
            if (!string.IsNullOrWhiteSpace(profile.DependsOnProfileIds))
                throw new ImportCheckException($"Export profile {profile.Id} has unresolved dependencies.");
            await ValidateAsync("Export", profile.Id, builder.BuildAsync(profile, ct));
        }
        foreach (var profile in imports)
        {
            CheckSchedule(profile.ScheduleType);
            profile.SourceConfig = credentials.CheckJson(profile.SourceConfig);
            credentials.CheckJson(profile.FormatConfig);
            credentials.CheckJson(profile.ColumnMappingsJson, JsonValueKind.Array);
            await ValidateAsync("Import", profile.Id, builder.BuildAsync(profile, ct));
        }
        return exports.Count + imports.Count;
    }

    private static void CheckSchedule(string? schedule)
    {
        if (!string.IsNullOrWhiteSpace(schedule) && schedule is not ("Manual" or "None" or "Webhook"))
            throw new ImportCheckException("A profile has a separate legacy schedule. Review trigger ownership before conversion.");
    }

    private static async Task ValidateAsync(string kind, int id, Task<LegacyWorkflowDraft> preview)
    {
        try
        {
            var (conversion, _) = await preview;
            if (conversion.Notes.Count > 0)
                throw new ImportCheckException($"{kind} profile {id} needs manual review before conversion.");
            if (WorkflowValidator.Validate(WorkflowNodeCatalog.Catalog, conversion.Workflow).Count > 0)
                throw new ImportCheckException($"{kind} profile {id} produces an invalid workflow.");
        }
        catch (Exception ex) when (ex is not (ImportCheckException or OperationCanceledException))
        {
            throw new ImportCheckException($"{kind} profile {id} could not be converted. Check its settings and schedules.");
        }
    }
}
