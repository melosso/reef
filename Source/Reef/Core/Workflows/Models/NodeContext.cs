using System.Text.Json.Nodes;
using Reef.Core.Nodes;
using Reef.Core.Workflows.Engine;

namespace Reef.Core.Workflows.Models;

public record NodeContext
{
    public required WorkflowDocument Workflow { get; init; }
    public required WorkflowNode Node { get; init; }
    public required int ExecutionId { get; init; }
    public required Dictionary<string, WorkflowItems> Inputs { get; init; }
    public required string WorkFolder { get; init; }
    public required JsonObject Config { get; init; }
    public required ExpressionScope Scope { get; init; }
    public Dictionary<string, object> State { get; init; } = new();
    // Rows any step of this run failed, shared by every step
    public List<FailedRow> RunFailures { get; init; } = new();
    public RowOrigins Origins { get; init; } = new();
    public Func<WorkflowNode, WorkflowItems, CancellationToken, Task<NodeResult>>? RunTool { get; init; }
    public List<SyncReservation> Reservations { get; init; } = [];

    // Separate item index per call: the work folder name includes it
    public NodeContext ForTool(WorkflowNode tool, Dictionary<string, WorkflowItems> inputs, int pass) => this with
    {
        Node = tool, Config = tool.Config ?? new JsonObject(), Inputs = inputs, State = new(), RunTool = null, Scope = Scope with { Item = null, ItemIndex = pass }
    };

    public WorkflowItems Input => Inputs.GetValueOrDefault(WorkflowPorts.Main) ?? new WorkflowItems();

    public (string Sql, Dictionary<string, string> Parameters) Sql(string key) =>
        WorkflowExpressions.Bind(ConfigPath.ToText(ConfigPath.Get(Config, key)), Scope, key);

    public string Shell(string key) => WorkflowExpressions.Shell(ConfigPath.ToText(ConfigPath.Get(Config, key)), Scope, key);
}
