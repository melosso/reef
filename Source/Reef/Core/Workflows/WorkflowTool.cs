using Reef.Core.Nodes;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows;

public sealed class WorkflowTool(string nodeType, string field, string value, string reason, Func<CancellationToken, Task<bool>> probe)
{
    private readonly Lock _gate = new();
    private Task<bool>? _result;
    private long _expires;

    public string NodeType { get; } = nodeType;
    public string Field { get; } = field;
    public string Value { get; } = value;
    public string Reason { get; } = reason;

    public bool UsedBy(WorkflowNode node) => !node.Disabled && node.Type == NodeType &&
        ConfigPath.ToText(ConfigPath.Get(node.Config, Field)) == Value;

    public Task<bool> AvailableAsync(CancellationToken ct)
    {
        lock (_gate)
        {
            if (_result is null || (_result.IsCompleted && Environment.TickCount64 >= _expires))
            {
                _expires = Environment.TickCount64 + 60_000;
                _result = CheckAsync();
            }
            return _result.WaitAsync(ct);
        }
    }

    private async Task<bool> CheckAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            return await probe(timeout.Token).WaitAsync(timeout.Token);
        }
        catch (Exception ex)
        {
            Serilog.Log.Debug(ex, "Workflow tool {Tool} unavailable", Value);
            return false;
        }
    }
}
