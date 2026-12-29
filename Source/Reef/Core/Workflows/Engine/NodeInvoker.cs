using Reef.Core.Workflows.Catalogs;
using Reef.Core.Workflows.Exceptions;
using Reef.Core.Workflows.Models;
using Reef.Core.Services;
using Serilog.Context;

namespace Reef.Core.Workflows.Engine;

public class NodeInvoker(IEnumerable<INodeExecutor> executors, WorkflowSecrets secrets)
{
    private const int FailuresInARow = 5;
    private readonly Dictionary<string, INodeExecutor> _executors = executors.SelectMany(e => e.Types.Select(t => (t, e))).ToDictionary(p => p.t, p => p.e);

    public async Task<NodeResult> InvokeAsync(NodeContext context, CancellationToken ct)
    {
        if (NodeConfig.Flag(context.Config, RunSettings.ExecuteOnce))
            context = context with { Inputs = context.Inputs.ToDictionary(i => i.Key, i => i.Value.WithRows(i.Value.Items.Take(1))) };
        var result = await RunAsync(context, ct);
        if (!NodeConfig.Flag(context.Config, RunSettings.AlwaysOutput) || result.Hold is not null || !result.Outputs.Values.All(o => o.IsEmpty))
            return result;
        var port = WorkflowNodeCatalog.Catalog.Find(context.Node.Type)!.OutputPorts(context.Config)[0];
        return result with { Outputs = new(result.Outputs) { [port] = WorkflowItems.FromRows([new()]) } };
    }

    private async Task<NodeResult> RunAsync(NodeContext context, CancellationToken ct)
    {
        if (!_executors.TryGetValue(context.Node.Type, out var executor) || WorkflowNodeCatalog.Catalog.Find(context.Node.Type) is not { } definition)
            throw new NodeExecutionException($"Node type '{context.Node.Type}' cannot run yet");

        var policy = StepErrors.Policy(definition, context.Config);
        var input = context.Input;
        if (!NodeConfig.Flag(context.Config, "RunPerRow") || input.Items.Count == 0)
            return await ExecuteAsync(executor, definition, context with { Scope = context.Scope with { Item = input.Items.FirstOrDefault() } }, policy, false, ct);

        var ports = definition.OutputPorts(context.Config);
        var results = new List<NodeResult>();
        var streak = 0;
        for (var i = 0; i < input.Items.Count; i++)
        {
            var row = input.WithRows([input.Items[i]]);
            // An API that is down would otherwise hold the run for every row's retries
            if (streak >= FailuresInARow)
            {
                results.Add(Failure(ports, row, $"Skipped, {FailuresInARow} rows in a row failed, last: {results[^1].Error}", policy, true, context.Origins));
                continue;
            }
            var inputs = new Dictionary<string, WorkflowItems>(context.Inputs) { [WorkflowPorts.Main] = row };
            var result = await ExecuteAsync(executor, definition, context with { Inputs = inputs, Scope = context.Scope with { Item = input.Items[i], ItemIndex = i } }, policy, true, ct);
            foreach (var made in result.Outputs.Values.SelectMany(o => o.Items))
                context.Origins.Link(made, input.Items[i]);
            streak = result.Error is null ? 0 : streak + 1;
            results.Add(result);
        }
        var ran = results.Where(r => r.Error is null).ToList();
        return new NodeResult
        {
            Outputs = results.SelectMany(r => r.Outputs).GroupBy(o => o.Key).ToDictionary(g => g.Key, g => WorkflowItems.Combine(g.Select(o => o.Value))),
            Activity = ran.Count == 0 ? results[0].Activity : StepActivity.Combine(ran),
            Hold = results.Select(r => r.Hold).FirstOrDefault(h => h is not null),
            Warning = Summary(results),
            RowsFailed = results.Any(r => r.RowsFailed),
            FailedRows = [.. results.SelectMany(r => r.FailedRows)],
            OnRunSuccess = Chain(results.Select(r => r.OnRunSuccess)),
            OnRunFailure = Chain(results.Select(r => r.OnRunFailure).Reverse())
        };
    }

    private async Task<NodeResult> ExecuteAsync(INodeExecutor executor, WorkflowNodeDefinition definition, NodeContext context, string policy, bool perRow, CancellationToken ct)
    {
        try
        {
            var config = WorkflowExpressions.Resolve(definition, secrets.Reveal(definition, context.Config), context.Scope);
            var result = await TryAsync(executor, context with { Config = config }, ct);
            if (!result.RowsFailed)
                return result;
            return policy switch
            {
                StepErrors.Stop => throw new NodeExecutionException(result.Warning ?? "Rows failed"),
                StepErrors.ErrorOutput => SplitFailed(result, context.Origins),
                _ => result
            };
        }
        catch (Exception ex) when (policy is StepErrors.Continue or StepErrors.ErrorOutput && !(ex is OperationCanceledException && ct.IsCancellationRequested))
        {
            return Failure(definition.OutputPorts(context.Config), WorkflowItems.Combine(context.Inputs.Values), StepErrors.Message(ex), policy, perRow, context.Origins);
        }
    }

    private static async Task<NodeResult> TryAsync(INodeExecutor executor, NodeContext context, CancellationToken ct)
    {
        var (tries, wait) = RunSettings.Retry(context.Config);
        for (var attempt = 1; ; attempt++)
        {
            using var scope = LogContext.PushProperty("Attempt", attempt);
            try
            {
                return await executor.ExecuteAsync(context, ct);
            }
            catch (Exception ex) when (attempt < tries && !ct.IsCancellationRequested)
            {
                ExecutionLogContext.Event("Node.Retry").Warning("Attempt {Attempt} of {Tries} failed with {ExceptionType}, retrying in {DelayMs} ms", attempt, tries, ex.GetType().Name, wait);
                await Task.Delay(wait, ct);
            }
        }
    }

    private static NodeResult Failure(string[] ports, WorkflowItems input, string error, string policy, bool perRow, RowOrigins origins)
    {
        var failures = (input.Items.Count == 0 ? [new()] : input.Items).Select(r => new FailedRow(r, error)).ToList();
        var rows = WorkflowItems.FromRows(failures.Select(f => origins.Link(f.WithError(), f.Row)));
        return new NodeResult
        {
            Outputs = policy == StepErrors.ErrorOutput
                ? new(ports.ToDictionary(p => p, _ => new WorkflowItems())) { [WorkflowPorts.Error] = perRow ? rows : rows.WithFiles(input.Files) }
                : new() { [WorkflowPorts.Main] = perRow ? rows : input },
            Activity = new("failed", 1),
            Warning = error,
            Error = error,
            RowsFailed = true,
            FailedRows = failures
        };
    }

    // Rows that failed inside a step that otherwise worked move to the error output
    private static NodeResult SplitFailed(NodeResult result, RowOrigins origins)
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
                [WorkflowPorts.Error] = WorkflowItems.FromRows(result.FailedRows.Select(f => origins.Link(f.WithError(), f.Row)))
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
