using System.Text.Json;
using System.Text.Json.Nodes;
using Reef.Core.Models;
using Reef.Core.Services;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Engine.Executors;

public class DeltaSyncNodeExecutor(DeltaSyncService deltas) : INodeExecutor
{
    public const string NotMatched = "not matched";
    public const string Deleted = "deleted";

    public IReadOnlyCollection<string> Types { get; } = ["deltasync"];

    public static string Scope(int workflowId, string nodeId) => $"workflow:{workflowId}:{nodeId}";

    public static string Scope(int workflowId, string nodeId, string[] columns) =>
        columns.Length == 1 ? Scope(workflowId, nodeId) : $"workflow:{workflowId}:sync:{JsonSerializer.Serialize(new { nodeId, columns })}";

    public static DeltaSyncConfig Settings(JsonObject config) => new()
    {
        Enabled = true,
        ReefIdColumn = NodeConfig.Text(config, "IdColumn"),
        MatchEntireRow = NodeConfig.Text(config, "MatchMode") == "EntireRow",
        HashAlgorithm = Or(NodeConfig.Text(config, "HashAlgorithm"), "SHA256"),
        IncludeDeleted = NodeConfig.Flag(config, "TrackDeletes"),
        DuplicateStrategy = Or(NodeConfig.Text(config, "DuplicateIds"), "Strict"),
        NullStrategy = Or(NodeConfig.Text(config, "EmptyIds"), "Strict"),
        NumericPrecision = int.TryParse(NodeConfig.Text(config, "DecimalPlaces"), out var precision) ? precision : 6,
        ReefIdNormalization = Or(NodeConfig.Text(config, "IdNormalization"), "Trim"),
        RemoveNonPrintable = NodeConfig.Flag(config, "RemoveNonPrintable")
    };

    public async Task<NodeResult> ExecuteAsync(NodeContext context, CancellationToken ct)
    {
        var config = context.Config;
        var input = context.Input;
        var settings = Settings(config);
        var columns = settings.KeyColumns;
        var scope = Scope(context.Workflow.Id ?? 0, context.Node.Id, columns);
        var rows = input.Items.Select(r => r.ToDictionary(c => c.Key, c => RowValues.Flat(c.Value) ?? DBNull.Value)).ToList();
        var sources = rows.Zip(input.Items).ToDictionary(p => (object)p.First, p => p.Second, ReferenceEqualityComparer.Instance);
        var result = await deltas.ProcessDeltaAsync(0, rows, settings, scope, NodeConfig.Flag(config, "LegacyImportHashes"));

        string[] keys = settings.MatchEntireRow ? [DeltaSyncIdentityService.RowHashColumn] : columns;
        var ids = new Dictionary<object, string>(ReferenceEqualityComparer.Instance);
        var passed = result.NewRows.Concat(result.ChangedRows).Select(r =>
        {
            var row = context.Origins.Link(r.ToDictionary(c => c.Key, c => (object?)c.Value), sources[r]);
            ids[row] = Id(row)!;
            return row;
        }).ToList();
        var groups = new Dictionary<string, WorkflowItems> { ["new"] = Group(result.NewRows), ["changed"] = Group(result.ChangedRows), ["unchanged"] = Group(result.UnchangedRows) };
        if (settings.IncludeDeleted)
        {
            var deleted = Group(result.DeletedReefIds.Select(id => DeltaSyncIdentityService.DeletedRow(id, columns)));
            groups[Deleted] = deleted;
            passed.AddRange(deleted.Items.Zip(result.DeletedReefIds).Select(p =>
            {
                var row = new Dictionary<string, object?>(p.First) { ["_ReefDeleted"] = true, ["_ReefDeletedAt"] = DateTime.UtcNow };
                ids[row] = p.Second;
                return row;
            }));
        }
        if (result.NotMatchedReefIds.Count > 0)
            groups[NotMatched] = Group(result.NotMatchedReefIds.Select(id => DeltaSyncIdentityService.DeletedRow(id, columns)));
        var outputColumns = input.Columns.ToList();
        if (settings.MatchEntireRow)
            outputColumns.Add(new(DeltaSyncIdentityService.RowHashColumn, "string"));
        else if (NodeConfig.Flag(config, "ExcludeIdColumn"))
        {
            outputColumns.RemoveAll(c => columns.Contains(c.Name, StringComparer.OrdinalIgnoreCase));
            foreach (var row in passed)
                foreach (var column in columns)
                    row.Remove(column);
        }
        if (settings.DuplicateStrategy == "Skip" || settings.NullStrategy == "Skip")
            groups["skipped"] = Group(result.SkippedRows.Select(s => new Dictionary<string, object>(s.Row) { ["_ReefSkipReason"] = s.Reason }));

        var retention = int.TryParse(NodeConfig.Text(config, "RetentionDays"), out var days) ? days : (int?)null;
        return new NodeResult
        {
            Outputs = { [WorkflowPorts.Main] = input.WithRows(passed, outputColumns) },
            Groups = groups,
            OnRunSuccess = async () =>
            {
                var failed = new HashSet<string>();
                foreach (var failure in context.RunFailures)
                {
                    var traced = context.Origins.Trace(failure.Row).Where(ids.ContainsKey).Select(r => ids[r]).ToList();
                    if (traced.Count > 0)
                        failed.UnionWith(traced);
                    else if (Id(failure.Row) is { } id)
                        failed.Add(id);
                }
                // Rows that failed before this step can have another ID here
                var failedRows = context.RunFailures.Select(f => f.Row).ToHashSet<object>(ReferenceEqualityComparer.Instance);
                if (failedRows.Count > 0)
                    failed.UnionWith(ids.Where(p => context.Origins.Trace((Dictionary<string, object?>)p.Key).Any(failedRows.Contains)).Select(p => p.Value));
                foreach (var id in failed)
                    result.NewHashState.Remove(id);
                result.DeletedReefIds.RemoveAll(failed.Contains);
                await deltas.CommitDeltaSyncAsync(0, context.ExecutionId, result, scope);
                if (retention is > 0)
                    // Passing deletes needs the old rows until the source returns
                    await deltas.CleanupOldStateAsync(0, retention.Value, scope, settings.IncludeDeleted);
            }
        };

        string? Id(Dictionary<string, object?> row)
        {
            var values = keys.Select(key => row.FirstOrDefault(c => c.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Value).ToArray();
            return values.Any(v => v is null or DBNull) ? null : DeltaSyncIdentityService.Key(values!, settings.ReefIdNormalization);
        }
    }

    private static WorkflowItems Group(IEnumerable<Dictionary<string, object>> rows) =>
        WorkflowItems.FromRows(rows.Select(r => r.ToDictionary(c => c.Key, c => c.Value is DBNull ? null : (object?)c.Value)));

    private static string Or(string value, string fallback) => value.Length > 0 ? value : fallback;
}
