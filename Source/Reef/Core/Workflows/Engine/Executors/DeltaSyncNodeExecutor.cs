using System.Text.Json;
using System.Text.Json.Nodes;
using Reef.Core.Models;
using Reef.Core.Services;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Engine.Executors;

public class DeltaSyncNodeExecutor(DeltaSyncService deltas) : INodeExecutor
{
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
        var result = await deltas.ProcessDeltaAsync(0, rows, settings, scope, NodeConfig.Flag(config, "LegacyImportHashes"));

        var passed = result.NewRows.Concat(result.ChangedRows).Select(r => r.ToDictionary(c => c.Key, c => (object?)c.Value)).ToList();
        var groups = new Dictionary<string, WorkflowItems> { ["new"] = Group(result.NewRows), ["changed"] = Group(result.ChangedRows), ["unchanged"] = Group(result.UnchangedRows) };
        if (settings.IncludeDeleted)
        {
            var deleted = Group(result.DeletedReefIds.Select(id => DeltaSyncIdentityService.DeletedRow(id, columns)));
            groups["deleted"] = deleted;
            passed.AddRange(deleted.Items.Select(row => new Dictionary<string, object?>(row)
            {
                ["_ReefDeleted"] = true, ["_ReefDeletedAt"] = DateTime.UtcNow
            }));
        }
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
                string[] keys = settings.MatchEntireRow ? [DeltaSyncIdentityService.RowHashColumn] : columns;
                foreach (var failure in context.RunFailures)
                {
                    var values = keys.Select(key => failure.Row.FirstOrDefault(c => c.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Value).ToArray();
                    if (values.Any(v => v is null or DBNull)) continue;
                    var id = DeltaSyncIdentityService.Key(values!, settings.ReefIdNormalization);
                    result.NewHashState.Remove(id);
                    result.DeletedReefIds.Remove(id);
                }
                await deltas.CommitDeltaSyncAsync(0, context.ExecutionId, result, scope);
                if (retention is > 0)
                    await deltas.CleanupOldStateAsync(0, retention.Value, scope);
            }
        };
    }

    private static WorkflowItems Group(IEnumerable<Dictionary<string, object>> rows) =>
        WorkflowItems.FromRows(rows.Select(r => r.ToDictionary(c => c.Key, c => c.Value is DBNull ? null : (object?)c.Value)));

    private static string Or(string value, string fallback) => value.Length > 0 ? value : fallback;
}
