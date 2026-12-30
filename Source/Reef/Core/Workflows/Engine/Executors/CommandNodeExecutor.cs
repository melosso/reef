using Reef.Core.Models;
using Reef.Core.Services;
using Reef.Core.Workflows.Exceptions;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Engine.Executors;

public class CommandNodeExecutor(ConnectionService connections, QueryExecutor queries) : INodeExecutor
{
    private static readonly string[] Kinds = ["Query", "StoredProcedure"];

    public IReadOnlyCollection<string> Types { get; } = ["command"];

    public async Task<NodeResult> ExecuteAsync(NodeContext context, CancellationToken ct)
    {
        var settings = context.Config;
        if (!Kinds.Contains(NodeConfig.Text(settings, "Runs"), StringComparer.OrdinalIgnoreCase))
            throw new NodeExecutionException("Runs has an unknown value");
        var config = new ProcessingConfig
        {
            Type = NodeConfig.Text(settings, "Runs"),
            Command = NodeConfig.Text(settings, "Command"),
            Timeout = int.TryParse(NodeConfig.Text(settings, "TimeoutSeconds"), out var timeout) && timeout > 0 ? timeout : 30
        };

        var input = context.Input;
        var processing = new ProcessingContext
        {
            ExecutionId = context.ExecutionId,
            RowCount = input.Items.Count,
            OutputPath = input.Files.LastOrDefault()?.Path,
            FileSizeBytes = input.Files.LastOrDefault()?.Size
        };

        var affected = await RunCommandAsync(context, config, processing, ct);
        return NodeResult.Main(input, affected >= 0 ? new("affected", affected) : null);
    }

    private async Task<int> RunCommandAsync(NodeContext context, ProcessingConfig config, ProcessingContext processing, CancellationToken ct)
    {
        var connection = await connections.GetByIdAsync(NodeConfig.Id(context.Config, "ConnectionId"))
            ?? throw new NodeExecutionException("Connection not found");
        var (sql, bound) = context.Sql("Command");
        config.Command = sql;
        var (command, parameters) = ProcessingCommandBuilder.Build(connection.Type, config, processing);
        foreach (var (name, value) in bound)
            parameters[name] = value;
        var (success, affected, error, _) = await queries.ExecuteCommandAsync(connection, command, parameters, config.Timeout, ct);
        return success ? affected : throw new NodeExecutionException(error ?? "Command failed");
    }
}
