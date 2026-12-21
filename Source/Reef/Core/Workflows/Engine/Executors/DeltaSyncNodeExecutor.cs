using Reef.Core.Models;
using Reef.Core.Services;
using Reef.Core.Workflows.Exceptions;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Engine.Executors;

public class DeltaSyncNodeExecutor(DeltaSyncService deltas) : INodeExecutor
{
    public IReadOnlyCollection<string> Types { get; } = ["deltasync"];

    public static string Scope(int workflowId, string nodeId) => $"workflow:{workflowId}:{nodeId}";

    public async Task<NodeResult> ExecuteAsync(NodeContext context, CancellationToken ct)
    {
        var config = context.Config;
        var column = NodeConfig.Text(config, "IdColumn");
        var input = context.Input;
        if (input.Items.Count > 0 && !input.Items[0].ContainsKey(column))
            throw new NodeExecutionException($"Unique id column {column} is not in the rows");

        var settings = new DeltaSyncConfig
        {
            Enabled = true,
            ReefIdColumn = column,
            HashAlgorithm = Or(NodeConfig.Text(config, "HashAlgorithm"), "SHA256"),
            IncludeDeleted = NodeConfig.Flag(config, "TrackDeletes"),
            DuplicateStrategy = Or(NodeConfig.Text(config, "DuplicateIds"), "Strict"),
            NullStrategy = Or(NodeConfig.Text(config, "EmptyIds"), "Strict"),
            NumericPrecision = int.TryParse(NodeConfig.Text(config, "DecimalPlaces"), out var precision) ? precision : 6,
            ReefIdNormalization = Or(NodeConfig.Text(config, "IdNormalization"), "Trim"),
            RemoveNonPrintable = NodeConfig.Flag(config, "RemoveNonPrintable")
        };
        var scope = Scope(context.Workflow.Id ?? 0, context.Node.Id);
        var rows = input.Items.Select(r => r.ToDictionary(c => c.Key, c => RowValues.Flat(c.Value) ?? DBNull.Value)).ToList();
        var result = await deltas.ProcessDeltaAsync(0, rows, settings, scope, NodeConfig.Flag(config, "LegacyImportHashes"));

        var passed = result.NewRows.Concat(result.ChangedRows).Select(r => r.ToDictionary(c => c.Key, c => (object?)c.Value)).ToList();
        if (settings.IncludeDeleted)
            passed.AddRange(result.DeletedReefIds.Select(id => new Dictionary<string, object?> { [column] = id, ["_ReefDeleted"] = true, ["_ReefDeletedAt"] = DateTime.UtcNow }));
        if (NodeConfig.Flag(config, "ExcludeIdColumn"))
            passed.ForEach(r => r.Remove(column));

        var groups = new Dictionary<string, WorkflowItems> { ["new"] = Group(result.NewRows), ["changed"] = Group(result.ChangedRows), ["unchanged"] = Group(result.UnchangedRows) };
        if (settings.IncludeDeleted)
            groups["deleted"] = Group(result.DeletedReefIds.Select(id => new Dictionary<string, object> { [column] = id }));
        if (settings.DuplicateStrategy == "Skip" || settings.NullStrategy == "Skip")
            groups["skipped"] = Group(result.SkippedRows.Select(s => new Dictionary<string, object>(s.Row) { ["_ReefSkipReason"] = s.Reason }));

        var retention = int.TryParse(NodeConfig.Text(config, "RetentionDays"), out var days) ? days : (int?)null;
        return new NodeResult
        {
            Outputs = { [WorkflowPorts.Main] = input.WithRows(passed) },
            Groups = groups,
            OnRunSuccess = async () =>
            {
                // Rows match on the id column so a failure after a step that renames it is still committed
                deltas.Retry(result, context.RunFailures.Select(f => f.Row.FirstOrDefault(c => c.Key.Equals(column, StringComparison.OrdinalIgnoreCase)).Value), settings.ReefIdNormalization);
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
