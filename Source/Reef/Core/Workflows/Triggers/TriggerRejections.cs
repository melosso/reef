using System.Collections.Concurrent;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Triggers;

// shortcut: kept in memory, store when history must survive restarts
public sealed class TriggerRejections
{
    private const int Kept = 20;
    private readonly ConcurrentDictionary<(int WorkflowId, string NodeId), ConcurrentQueue<WebhookRejection>> _entries = new();

    public void Add(int workflowId, string nodeId, int status, string reason)
    {
        var queue = _entries.GetOrAdd((workflowId, nodeId), _ => new());
        queue.Enqueue(new(DateTime.UtcNow, status, reason));
        while (queue.Count > Kept)
            queue.TryDequeue(out _);
    }

    public List<WebhookRejection> List(int workflowId, string nodeId) =>
        _entries.TryGetValue((workflowId, nodeId), out var queue) ? [.. queue.Reverse()] : [];
}
