using Reef.Core.Workflows.Catalogs;
using Reef.Core.Workflows.Exceptions;
using Reef.Core.Workflows.Models;
using Serilog;

namespace Reef.Core.Workflows.Engine;

public class NodeInvoker(IEnumerable<INodeExecutor> executors, WorkflowSecrets secrets)
{
    private readonly Dictionary<string, INodeExecutor> _executors = executors.SelectMany(e => e.Types.Select(t => (t, e))).ToDictionary(p => p.t, p => p.e);

    public async Task<NodeResult> InvokeAsync(NodeContext context, CancellationToken ct)
    {
        if (!_executors.TryGetValue(context.Node.Type, out var executor) || WorkflowNodeCatalog.Catalog.Find(context.Node.Type) is not { } definition)
            throw new NodeExecutionException($"Node type '{context.Node.Type}' cannot run yet");

        var policy = StepErrors.Policy(definition, context.Config);
        var input = context.Input;
        if (!NodeConfig.Flag(context.Config, "RunPerRow") || input.Items.Count == 0)
            return await ExecuteAsync(executor, definition, context with { Scope = context.Scope with { Item = input.Items.FirstOrDefault() } }, policy, false, ct);

        var results = new List<NodeResult>();
        for (var i = 0; i < input.Items.Count; i++)
        {
            var inputs = new Dictionary<string, WorkflowItems>(context.Inputs) { [WorkflowPorts.Main] = input.WithRows([input.Items[i]]) };
            results.Add(await ExecuteAsync(executor, definition, context with { Inputs = inputs, Scope = context.Scope with { Item = input.Items[i], ItemIndex = i } }, policy, true, ct));
        }
        var ran = results.Where(r => r.Error is null).ToList();
        return new NodeResult
        {
            Outputs = results.SelectMany(r => r.Outputs).GroupBy(o => o.Key).ToDictionary(g => g.Key, g => WorkflowItems.Combine(g.Select(o => o.Value))),
            Activity = ran.Count == 0 ? results[0].Activity : StepActivity.Combine(ran),
            Hold = results.Select(r => r.Hold).FirstOrDefault(h => h is not null),
            Warning = Summary(results),
            RowsFailed = results.Any(r => r.RowsFailed),
            OnRunSuccess = Chain(results.Select(r => r.OnRunSuccess)),
            OnRunFailure = Chain(results.Select(r => r.OnRunFailure).Reverse())
        };
    }

    private async Task<NodeResult> ExecuteAsync(INodeExecutor executor, WorkflowNodeDefinition definition, NodeContext context, string policy, bool perRow, CancellationToken ct)
    {
        try
        {
            var config = WorkflowExpressions.Resolve(definition, secrets.Reveal(definition, context.Config), context.Scope);
            var result = await executor.ExecuteAsync(context with { Config = config }, ct);
            if (!result.RowsFailed)
                return result;
            return policy switch
            {
                StepErrors.Stop => throw new NodeExecutionException(result.Warning ?? "Rows failed"),
                StepErrors.ErrorOutput => SplitFailed(result),
                _ => result
            };
        }
        catch (Exception ex) when (policy is StepErrors.Continue or StepErrors.ErrorOutput && !(ex is OperationCanceledException && ct.IsCancellationRequested))
        {
            Log.Warning(ex, "Workflow {WorkflowId} node {NodeId} failed and the run goes on", context.Workflow.Id, context.Node.Id);
            return Failure(context.Inputs.Values.FirstOrDefault() ?? new WorkflowItems(), StepErrors.Message(ex), policy, perRow);
        }
    }

    private static NodeResult Failure(WorkflowItems input, string error, string policy, bool perRow)
    {
        var failed = (input.Items.Count == 0 ? [new()] : input.Items).Select(r => new FailedRow(r, error).WithError());
        var rows = WorkflowItems.FromRows(failed);
        return new NodeResult
        {
            Outputs = policy == StepErrors.ErrorOutput
                ? new() { [WorkflowPorts.Main] = new WorkflowItems(), [WorkflowPorts.Error] = perRow ? rows : rows.WithFiles(input.Files) }
                : new() { [WorkflowPorts.Main] = perRow ? rows : input },
            Activity = new("failed", 1),
            Warning = error,
            Error = error,
            RowsFailed = true
        };
    }

    // Rows that failed inside a step that otherwise worked move to the error output
    private static NodeResult SplitFailed(NodeResult result)
    {
        if (result.FailedRows.Count == 0)
            return result;
        var failed = result.FailedRows.Select(f => f.Row).ToHashSet<object>(ReferenceEqualityComparer.Instance);
        var main = result.Outputs[WorkflowPorts.Main];
        return result with
        {
            Outputs = new()
            {
                [WorkflowPorts.Main] = main.WithRows(main.Items.Where(r => !failed.Contains(r))),
                [WorkflowPorts.Error] = WorkflowItems.FromRows(result.FailedRows.Select(f => f.WithError()))
            }
        };
    }

    private static string? Summary(List<NodeResult> results)
    {
        var errors = results.Select(r => r.Error).OfType<string>().ToList();
        var parts = results.Where(r => r.Error is null).Select(r => r.Warning).OfType<string>().ToList();
        if (errors.Count > 0)
            parts.Insert(0, $"{errors.Count} of {results.Count} rows failed, first: {errors[0]}");
        return parts.Count == 0 ? null : string.Join(" ", parts);
    }

    private static Func<Task>? Chain(IEnumerable<Func<Task>?> steps)
    {
        var list = steps.OfType<Func<Task>>().ToList();
        return list.Count == 0 ? null : async () =>
        {
            foreach (var step in list)
                await step();
        };
    }
}
