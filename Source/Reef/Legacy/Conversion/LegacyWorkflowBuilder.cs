using System.Text.Json.Nodes;
using Reef.Core.Models;
using Reef.Core.Workflows.Catalogs;
using Reef.Core.Workflows.Models;
using Reef.Legacy.Models;

namespace Reef.Legacy.Conversion;

internal sealed class LegacyWorkflowBuilder(LegacyProfileReader legacy)
{
    public async Task<LegacyWorkflowDraft> BuildAsync(Profile profile, CancellationToken ct)
    {
        var conversion = ProfileWorkflowConverter.FromExport(profile);
        conversion.Workflow.Active = profile.IsEnabled && !conversion.Workflow.Nodes.Any(n => n.Disabled);
        return new(conversion, await AddTriggersAsync(conversion.Workflow, "ProfileId", profile.Id, ct));
    }

    public async Task<LegacyWorkflowDraft> BuildAsync(ImportProfile profile, CancellationToken ct)
    {
        var conversion = ProfileWorkflowConverter.FromImport(profile, await legacy.OutputTargetsAsync(profile.Id, ct));
        conversion.Workflow.Active = profile.IsEnabled && !conversion.Workflow.Nodes.Any(n => n.Disabled);
        return new(conversion, await AddTriggersAsync(conversion.Workflow, "ImportProfileId", profile.Id, ct));
    }

    private async Task<Dictionary<string, string>> AddTriggersAsync(WorkflowDocument workflow, string column, int id, CancellationToken ct)
    {
        var profileJobs = await legacy.JobsAsync(column, id, ct);
        var first = workflow.Edges.FirstOrDefault(e => e.From == WorkflowChain.Start)?.To;
        var y = 160.0;
        void Add(string nodeId, string type, JsonObject config, bool disabled)
        {
            workflow.Nodes.Add(new WorkflowNode { Id = nodeId, Type = type, X = 0, Y = y += 160, Config = config, Disabled = disabled });
            if (first is not null)
                workflow.Edges.Add(new WorkflowEdge { From = nodeId, To = first });
        }

        var schedules = 0;
        foreach (var job in profileJobs)
        {
            if (job.ScheduleType == ScheduleType.Manual)
                continue;
            if (JobSchedule.ToTrigger(job) is not { } trigger)
                throw new InvalidOperationException($"Job {job.Id} has no equivalent workflow schedule.");
            Add($"schedule{++schedules}", "schedule", trigger, !job.IsEnabled || job.Status == JobStatus.Disabled);
        }

        var tokens = await legacy.WebhooksAsync(column, id, ct);
        var hashes = new Dictionary<string, string>();
        foreach (var (token, active) in tokens)
        {
            var nodeId = $"webhook{hashes.Count + 1}";
            Add(nodeId, WorkflowNodeCatalog.Webhook, new JsonObject(), !active);
            hashes[nodeId] = token;
        }
        return hashes;
    }
}
