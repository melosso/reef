using Reef.Core.Models;
using Reef.Core.Services;
using Reef.Core.Targets;
using Reef.Core.Workflows.Exceptions;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Engine.Executors;

public class WriteNodeExecutor(ConnectionService connections, DatabaseImportTarget database, LocalFileImportTarget localFile) : INodeExecutor
{
    public IReadOnlyCollection<string> Types { get; } = ["write"];

    public async Task<NodeResult> ExecuteAsync(NodeContext context, CancellationToken ct)
    {
        var config = context.Config;
        var isLocal = NodeConfig.Text(config, "To") == "LocalFile";
        var connection = isLocal ? null : await connections.GetByIdAsync(NodeConfig.Id(config, "ConnectionId"))
            ?? throw new NodeExecutionException("Target connection not found");
        var format = NodeConfig.Text(config, "FileFormat") is { Length: > 0 } fileFormat ? fileFormat : "CSV";
        var filePath = NodeConfig.Text(config, "FilePath");
        var write = new ImportWriteContext
        {
            TargetType = isLocal ? "LocalFile" : "Database",
            TargetConnection = connection,
            TargetTable = NodeConfig.Text(config, "Table"),
            LoadStrategy = NodeConfig.Text(config, "Load") is { Length: > 0 } load ? load : "Upsert",
            UpsertKeyColumns = [.. NodeConfig.Text(config, "KeyColumns").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)],
            CommandTimeoutSeconds = Number(config, "TimeoutSeconds", 120),
            BatchSize = Number(config, "BatchSize", 500),
            TargetFilePath = filePath.Length == 0 ? null : FileNames.Generate(filePath, context.Workflow.Name, format.ToLowerInvariant(), context.ExecutionId),
            TargetFormat = format,
            TargetWriteMode = NodeConfig.Text(config, "ExistingFile") is { Length: > 0 } mode ? mode : "Overwrite"
        };
        IImportTarget target = isLocal ? localFile : database;

        var input = context.Input;
        var rows = input.Items.Select(r => RowValues.Flat(r)).ToList();
        var results = new List<ImportBatchResult>();
        var failures = new List<FailedRow>();
        if (write.LoadStrategy.Equals("FullReplace", StringComparison.OrdinalIgnoreCase))
        {
            var result = await target.FullReplaceAsync(rows, write, ct);
            results.Add(result);
            failures.AddRange(Failed(result, input.Items));
        }
        else
            foreach (var (batch, source) in rows.Chunk(write.BatchSize).Zip(input.Items.Chunk(write.BatchSize)))
            {
                var result = await target.WriteBatchAsync(batch, write, ct);
                results.Add(result);
                failures.AddRange(Failed(result, source));
            }

        var failed = results.Sum(r => r.RowsFailed);
        var firstError = results.SelectMany(r => r.Errors).Select(e => e.ErrorMessage).FirstOrDefault();
        return new NodeResult
        {
            Outputs = { [WorkflowPorts.Main] = input },
            Activity = new("written", results.Sum(r => r.RowsInserted + r.RowsUpdated)),
            Warning = failed == 0 ? null : $"{failed} rows were not written, first: {firstError}",
            RowsFailed = failed > 0,
            FailedRows = failures
        };
    }

    // A negative row number means the whole batch failed
    private static IEnumerable<FailedRow> Failed(ImportBatchResult result, IReadOnlyList<Dictionary<string, object?>> source) => result.Errors.SelectMany(e =>
        e.RowNumber < 0 && source.Count > 0 ? source.Select(r => new FailedRow(r, e.ErrorMessage))
        : [new FailedRow(e.RowNumber > 0 && e.RowNumber <= source.Count ? source[e.RowNumber - 1] : [], e.ErrorMessage)]);

    private static int Number(System.Text.Json.Nodes.JsonObject config, string key, int fallback) =>
        int.TryParse(NodeConfig.Text(config, key), out var value) && value > 0 ? value : fallback;
}
