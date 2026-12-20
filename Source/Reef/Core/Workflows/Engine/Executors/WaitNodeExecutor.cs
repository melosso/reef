using System.Globalization;
using System.Text.Json.Nodes;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Engine.Executors;

// shortcut: the run waits in memory and a restart ends it, store a timed hold when waits over an hour are needed
public class WaitNodeExecutor : INodeExecutor
{
    public static readonly TimeSpan Longest = TimeSpan.FromHours(1);

    public IReadOnlyCollection<string> Types { get; } = ["wait"];

    public async Task<NodeResult> ExecuteAsync(NodeContext context, CancellationToken ct)
    {
        await Task.Delay(Duration(context.Config) ?? TimeSpan.Zero, ct);
        return NodeResult.Main(context.Input);
    }

    // Null when the amount is not above zero or over the longest wait
    public static TimeSpan? Duration(JsonObject config)
    {
        if (!double.TryParse(NodeConfig.Text(config, "Amount"), NumberStyles.Float, CultureInfo.InvariantCulture, out var amount))
            return null;
        var seconds = NodeConfig.Text(config, "Unit") switch { "Hours" => amount * 3600, "Minutes" => amount * 60, _ => amount };
        return seconds > 0 && seconds <= Longest.TotalSeconds ? TimeSpan.FromSeconds(seconds) : null;
    }
}
