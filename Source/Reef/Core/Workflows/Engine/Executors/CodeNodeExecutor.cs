using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Engine.Executors;

public class CodeNodeExecutor : INodeExecutor
{
    private const int DefaultTimeout = 30;
    // Peak of one step: the 512 MB limit plus one text value of 1 GB
    private const long MemoryPerStep = 1536L * 1024 * 1024;
    private const int MaxRunning = 4;
    private static readonly SemaphoreSlim Running = new(Slots(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes));

    public IReadOnlyCollection<string> Types { get; } = ["code"];

    public static int Slots(long memory) => (int)Math.Clamp(memory / MemoryPerStep, 1, MaxRunning);

    public async Task<NodeResult> ExecuteAsync(NodeContext context, CancellationToken ct)
    {
        var input = context.Input;
        var timeout = int.TryParse(NodeConfig.Text(context.Config, "TimeoutSeconds"), out var seconds) && seconds > 0 ? seconds : DefaultTimeout;
        List<CodeRow> made;
        await Running.WaitAsync(ct);
        try
        {
            made = await Task.Run(() => CodeSandbox.Run(NodeConfig.Text(context.Config, "Code"), input.Items, timeout, ct), ct);
        }
        finally
        {
            Running.Release();
        }
        var rows = made.Select(row => row.Source is { } source && source >= 0 && source < input.Items.Count ? context.Origins.Link(row.Values, input.Items[source]) : row.Values).ToList();
        return NodeResult.Main(input.WithRows(rows, WorkflowColumn.Infer(rows)));
    }
}
