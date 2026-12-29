using System.Collections.Concurrent;

namespace Reef.Core.Workflows.Engine;

// The runs of this process that can be stopped
public sealed class RunningWorkflows
{
    private readonly ConcurrentDictionary<int, CancellationTokenSource> _runs = new();

    public void Add(int runId, CancellationTokenSource stop) => _runs[runId] = stop;

    public void Remove(int runId) => _runs.TryRemove(runId, out _);

    public async Task<bool> StopAsync(int runId)
    {
        if (!_runs.TryRemove(runId, out var stop))
            return false;
        try
        {
            await stop.CancelAsync();
            return true;
        }
        catch (ObjectDisposedException)
        {
            // The run ended at this moment
            return false;
        }
    }
}
