using System.Text.Json;
using System.Text.Json.Nodes;
using Reef.Core.Agents;
using Reef.Core.Services;
using Reef.Core.Workflows.Catalogs;
using Reef.Core.Workflows.Exceptions;
using Reef.Core.Workflows.Models;
using Reef.Core.Workflows.Triggers;

namespace Reef.Core.Workflows.Engine;

public class WorkflowEngine(WorkflowService workflows, WorkflowRunStore runs, NodeInvoker invoker, NotificationService notifications,
    WorkflowHoldStore holds, WorkflowCheckpointCodec checkpoints, DatabaseConfig database, ExecutionLogContext logs, DeltaSyncService deltas, RunningWorkflows running)
{
    // Run ids restart per database, so two Reef instances on one host would share and delete each other's folders
    private readonly string _folderKey = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(database.ConnectionString)))[..8];

    private const int SampleCount = 20;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<WorkflowExecution> RunAsync(int workflowId, string? triggerNodeId, WorkflowItems? triggerItems = null, CancellationToken ct = default, int? savedRunId = null)
    {
        var (_, finish) = await StartAsync(workflowId, triggerNodeId, triggerItems, ct, savedRunId);
        return await finish(ct);
    }

    // Records the run first, so a caller can answer with its id and finish in the background
    public async Task<(WorkflowExecution Run, Func<CancellationToken, Task<WorkflowExecution>> Finish)> StartAsync(int workflowId, string? triggerNodeId, WorkflowItems? triggerItems = null, CancellationToken ct = default, int? savedRunId = null)
    {
        var workflow = await workflows.GetAsync(workflowId, ct) ?? throw new KeyNotFoundException("Workflow not found");
        // Without a manual trigger a run by hand starts at the schedule, a webhook needs its request
        var trigger = (triggerNodeId is null
                ? workflow.Nodes.FirstOrDefault(n => n.Type == "manual") ?? workflow.Nodes.FirstOrDefault(n => n.Type == "schedule" && !n.Disabled)
                : workflow.Nodes.FirstOrDefault(n => n.Id == triggerNodeId))
            ?? throw new KeyNotFoundException(triggerNodeId is null ? "Add a manual trigger to run this workflow by hand" : $"Trigger '{triggerNodeId}' not found");
        if (WorkflowNodeCatalog.Catalog.Find(trigger.Type)?.Group != WorkflowNodeGroups.Triggers)
            throw new InvalidOperationException($"Node '{trigger.Id}' is not a trigger");
        if (trigger.Disabled)
            throw new InvalidOperationException($"Trigger '{trigger.Id}' is disabled");

        var run = new WorkflowExecution { WorkflowId = workflowId, WorkflowVersion = workflow.Version, TriggerNodeId = trigger.Id, StartedAt = DateTime.UtcNow };
        if (savedRunId is { } savedId)
        {
            run.Id = savedId;
            await runs.StartSavedAsync(run, ct);
        }
        else
            run.Id = await runs.StartAsync(run, ct);

        var state = new WorkflowRunState { Workflow = workflow, Run = run, Graph = new WorkflowGraph(workflow, trigger.Id), TriggerNodeId = trigger.Id, Origins = new RowOrigins(WorkflowExpressions.ReadsItem(workflow)) };
        state.Pending.AddFirst(new PendingNode(trigger, new() { [WorkflowPorts.Main] = triggerItems ?? new WorkflowItems() }));
        return (run, token => ContinueAsync(state, token));
    }

    // Approved rows leave on approved, rejected rows on rejected, then the run continues where it paused
    public async Task<WorkflowExecution> ResumeAsync(WorkflowHold hold, bool approved, CancellationToken ct = default)
    {
        var run = await runs.GetAsync(hold.WorkflowExecutionId, ct) ?? throw new KeyNotFoundException("Run not found");
        using var logScope = logs.Run(run);
        WorkflowRunState state;
        try
        {
            var saved = checkpoints.Read(hold.Payload);
            WorkflowCheckpointCodec.WriteFiles(saved, WorkFolder(run.Id));
            var (origins, failures) = WorkflowCheckpointCodec.Rows(saved);
            var graph = new WorkflowGraph(saved.Workflow, saved.TriggerNodeId);
            PendingNode Node(CheckpointStep step) => new(graph.Nodes[step.NodeId], step.Inputs);
            state = new WorkflowRunState
            {
                Workflow = saved.Workflow,
                Run = run,
                Graph = graph,
                TriggerNodeId = saved.TriggerNodeId,
                Pending = new(saved.Pending.Select(Node)),
                Waiting = [.. saved.Waiting.Select(Node)],
                Latest = saved.Latest,
                States = saved.States,
                Passes = saved.Passes,
                Origins = origins,
                Failures = failures,
                Reserved = saved.Rows?.Reservations ?? []
            };
            var outputs = new Dictionary<string, WorkflowItems> { [approved ? WorkflowNodeCatalog.Approved : WorkflowNodeCatalog.Rejected] = saved.Paused.Inputs.Values.First() };
            state.Latest[hold.NodeId] = outputs;
            origins.Record(hold.NodeId, outputs);
            if (run.Nodes.LastOrDefault(n => n.NodeId == hold.NodeId && n.Status == WorkflowRunStatus.Waiting) is { } record)
            {
                record.Status = WorkflowRunStatus.Success;
                record.CompletedAt = DateTime.UtcNow;
                record.ErrorMessage = $"{(approved ? "Approved" : "Rejected")} by {hold.DecidedBy}";
                record.OutputSampleJson = Sample(outputs, HiddenFields.Of(saved.Workflow, saved.TriggerNodeId), graph.Nodes[hold.NodeId].Type);
                await runs.UpdateNodeAsync(record);
            }
            Push(state.Pending, Deliver(graph, hold.NodeId, outputs, state.Waiting));
        }
        catch (Exception ex)
        {
            ExecutionLogContext.Event("Workflow.ResumeFailed").Error(ex, "Workflow could not resume after approval");
            run.Status = WorkflowRunStatus.Failed;
            run.ErrorMessage = $"Could not resume after the approval: {ex.Message}";
            run.CompletedAt = DateTime.UtcNow;
            await runs.CompleteAsync(run);
            await ReleaseAsync(hold);
            return run;
        }
        run.Status = WorkflowRunStatus.Running;
        run.ErrorMessage = null;
        await runs.CompleteAsync(run);
        run = await ContinueAsync(state, ct);
        await holds.ClearAsync(hold.Guid);
        return run;
    }

    private async Task<WorkflowExecution> ContinueAsync(WorkflowRunState state, CancellationToken outer)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(outer);
        var ct = stop.Token;
        bool Stopped() => ct.IsCancellationRequested && !outer.IsCancellationRequested;
        var (workflow, run, graph, pending, waiting, latest, states, passes) = (state.Workflow, state.Run, state.Graph, state.Pending, state.Waiting, state.Latest, state.States, state.Passes);
        using var runScope = logs.Run(run);
        var hidden = HiddenFields.Of(workflow, state.TriggerNodeId);
        var resumed = run.Nodes.Count > 0;
        ExecutionLogContext.Event(resumed ? "Workflow.Resumed" : "Workflow.Started")
            .Information("Workflow {Action} from {Trigger}", resumed ? "resumed" : "started", run.TriggerNodeId);
        var commits = new List<(string NodeId, int Pass, Func<Task> Commit)>();
        var (failures, origins) = (state.Failures, state.Origins);
        string? failedNode = null;
        var undos = new List<Func<Task>>();
        PendingNode? paused = null;
        ApprovalRequest? request = null;
        string? checkpoint = null;
        var workFolder = Directory.CreateDirectory(WorkFolder(run.Id)).FullName;
        running.Add(run.Id, stop);
        try
        {
            while (Next(pending, waiting) is { } step)
            {
                var (node, inputs) = step;
                if (Stopped())
                {
                    run.Status = WorkflowRunStatus.Failed;
                    failedNode = node.Id;
                    run.ErrorMessage = $"Stopped before {Title(node)}";
                    break;
                }
                var pass = passes.GetValueOrDefault(node.Id);
                using var nodeScope = ExecutionLogContext.Node(node, pass + 1);
                if (pass >= workflow.MaxPasses)
                {
                    run.Status = WorkflowRunStatus.Failed;
                    failedNode = node.Id;
                    ExecutionLogContext.Event("Node.PassLimit").Error("Reached the limit of {MaxPasses} passes", workflow.MaxPasses);
                    run.ErrorMessage = $"{node.Name ?? node.Id}: stopped after {workflow.MaxPasses} passes, the pass limit of this workflow";
                    break;
                }
                passes[node.Id] = pass + 1;

                var record = new NodeRun { WorkflowExecutionId = run.Id, NodeId = node.Id, Iteration = pass, StartedAt = DateTime.UtcNow };
                if (node.Id != state.TriggerNodeId)
                    record.InputSampleJson = Sample(inputs, hidden);
                if (node.Id != state.TriggerNodeId && inputs.Values.All(i => i.IsEmpty) && SkipsWhenEmpty(node))
                {
                    await SkipAsync(run, record);
                    var empty = inputs.Values.First();
                    latest[node.Id] = (WorkflowNodeCatalog.Catalog.Find(node.Type)?.OutputPorts(node.Config ?? new JsonObject()) ?? WorkflowPorts.Single).Where(p => p != WorkflowPorts.Error).ToDictionary(p => p, _ => empty);
                    origins.Record(node.Id, latest[node.Id]);
                    Push(pending, Deliver(graph, node.Id, latest[node.Id], waiting));
                    continue;
                }
                // A step that is off hands its rows to its first output
                if (node.Disabled && node.Id != state.TriggerNodeId)
                {
                    var through = WorkflowItems.Combine(inputs.Values);
                    record.ErrorMessage = "Step disabled. Output rows are the same as the input rows.";
                    record.RowCount = through.Items.Count;
                    await SkipAsync(run, record);
                    var port = WorkflowNodeCatalog.Catalog.Find(node.Type)?.OutputPorts(node.Config ?? new JsonObject()).FirstOrDefault() ?? WorkflowPorts.Main;
                    latest[node.Id] = new() { [port] = through };
                    origins.Record(node.Id, latest[node.Id]);
                    Push(pending, Deliver(graph, node.Id, latest[node.Id], waiting));
                    continue;
                }

                var context = new NodeContext
                {
                    Workflow = workflow,
                    Node = node,
                    ExecutionId = run.Id,
                    Inputs = inputs,
                    WorkFolder = workFolder,
                    Config = node.Config ?? new JsonObject(),
                    Scope = new ExpressionScope(workflow, run.Id, latest, pass, Origins: origins),
                    State = states.TryGetValue(node.Id, out var kept) ? kept : states[node.Id] = new(),
                    RunFailures = failures,
                    Origins = origins,
                    Reservations = state.Reservations
                };
                context = context with { RunTool = (tool, input, token) => RunToolAsync(state, context, tool, input, hidden, token) };
                // saved before the step runs so the canvas can follow it
                await runs.SaveNodeAsync(record);
                Dictionary<string, WorkflowItems> outputs;
                try
                {
                    var result = await invoker.InvokeAsync(context, ct);
                    outputs = result.Outputs;
                    // Failed rows run again next time, Continue means the failure is accepted
                    if (WorkflowNodeCatalog.Catalog.Find(node.Type) is { } definition && StepErrors.Policy(definition, context.Config) is StepErrors.Rows or StepErrors.ErrorOutput)
                        failures.AddRange(result.FailedRows);
                    if (result.Hold is { } hold)
                    {
                        record.Status = WorkflowRunStatus.Waiting;
                        record.RowCount = inputs.Values.Sum(i => i.Items.Count);
                        paused = step;
                        request = hold;
                    }
                    else
                    {
                        record.Status = result.RowsFailed ? WorkflowRunStatus.Warning : WorkflowRunStatus.Success;
                        record.ErrorMessage = result.Warning;
                        if (result.OnRunSuccess is { } commit)
                            commits.Add((node.Id, pass + 1, commit));
                        if (result.OnRunFailure is { } undo)
                            undos.Insert(0, undo);
                        record.RowCount = outputs.Values.Sum(o => o.Items.Count);
                        record.OutputSampleJson = Sample(outputs, hidden, node.Type, result);
                    }
                }
                catch (Exception ex)
                {
                    ExecutionLogContext.Event("Node.Failed").Error(ex,
                        "{NodeType} failed after {DurationMs} ms. See the run for details",
                        node.Type, (long)(DateTime.UtcNow - record.StartedAt).TotalMilliseconds);
                    record.ErrorMessage = ex is OperationCanceledException && ct.IsCancellationRequested ? "Stopped before it finished" : StepErrors.Message(ex);
                    outputs = new() { [WorkflowPorts.Main] = inputs.Values.First() };
                    record.Status = WorkflowRunStatus.Failed;
                    run.Status = WorkflowRunStatus.Failed;
                    failedNode = node.Id;
                    run.ErrorMessage = $"{Title(node)}: {record.ErrorMessage}";
                }
                finally
                {
                    record.CompletedAt = DateTime.UtcNow;
                    if (record.Status is WorkflowRunStatus.Warning or WorkflowRunStatus.Success)
                        ExecutionLogContext.Event("Node.Completed").Write(
                            record.Status == WorkflowRunStatus.Warning ? Serilog.Events.LogEventLevel.Warning : Serilog.Events.LogEventLevel.Debug,
                            "{NodeType} finished with {Status}, {RowCount} rows in {DurationMs} ms",
                            node.Type, record.Status, record.RowCount, (long)(record.CompletedAt.Value - record.StartedAt).TotalMilliseconds);
                    run.Nodes.Add(record);
                    await runs.UpdateNodeAsync(record);
                }
                if (run.Status == WorkflowRunStatus.Failed || paused is not null)
                    break;
                latest[node.Id] = outputs;
                origins.Record(node.Id, outputs);
                Push(pending, Deliver(graph, node.Id, outputs, waiting));
            }
            if (paused is not null)
                checkpoint = checkpoints.Pack(state, paused, workFolder);
        }
        finally
        {
            running.Remove(run.Id);
            Directory.Delete(workFolder, recursive: true);
        }

        run.Stopped = run.Status == WorkflowRunStatus.Failed && Stopped();
        if (paused is null && run.Status != WorkflowRunStatus.Failed)
        {
            foreach (var node in workflow.Nodes.Where(n => graph.Reachable.Contains(n.Id) && !passes.ContainsKey(n.Id)))
                await SkipAsync(run, new NodeRun { WorkflowExecutionId = run.Id, NodeId = node.Id, StartedAt = DateTime.UtcNow });
            run.Status = WorkflowRunStatus.Success;
            var warnings = run.Nodes.Where(n => n.Status == WorkflowRunStatus.Warning).GroupBy(n => n.NodeId).Select(g => $"{Title(graph.Nodes[g.Key])}: {g.Last().ErrorMessage}").ToList();
            warnings.AddRange(WorkflowGraph.Unconnected(workflow)
                .Select(n => $"{Title(n)} was skipped because it isn't connected. Connect it or disable it."));
            run.ErrorMessage = warnings.Count == 0 ? null : string.Join('\n', warnings);
        }
        try
        {
            foreach (var (nodeId, pass, commit) in commits.Where(c => failedNode is null || !graph.Reaches(c.NodeId, failedNode)))
            {
                using var nodeScope = ExecutionLogContext.Node(graph.Nodes[nodeId], pass);
                await commit();
            }
        }
        catch (Exception ex)
        {
            ExecutionLogContext.Event("Workflow.CommitFailed").Error(ex, "Workflow could not save its run state");
            run.ErrorMessage = run.Status == WorkflowRunStatus.Failed
                ? $"{run.ErrorMessage} Smart Sync state was not saved: {ex.Message}"
                : $"Output was written but the Smart Sync state was not saved: {ex.Message}";
            run.Status = WorkflowRunStatus.Failed;
        }
        // A pause that could not save everything also lets go of what it did save
        if (paused is null || run.Status == WorkflowRunStatus.Failed)
        {
            foreach (var reserved in Enumerable.Reverse(paused is null ? state.Reserved : [.. state.Reserved, .. state.Reservations]))
            {
                var all = paused is not null || failedNode is not null && graph.Reaches(reserved.NodeId, failedNode);
                var failed = all ? null : reserved.FailedIds(failures, origins);
                try
                {
                    await deltas.ReleaseAsync(reserved.Scope, reserved.Rows.Where(r => failed?.Contains(r.Key) ?? true));
                }
                catch (Exception ex)
                {
                    ExecutionLogContext.Event("Workflow.ReleaseFailed").Error(ex, "Workflow could not release rows for the next run");
                    run.ErrorMessage += $" Failed rows are not sent again: {ex.Message}";
                    run.Status = WorkflowRunStatus.Failed;
                }
            }
        }
        if (run.Status == WorkflowRunStatus.Failed)
        {
            foreach (var undo in undos)
            {
                try
                {
                    await undo();
                }
                catch (Exception ex)
                {
                    ExecutionLogContext.Event("Workflow.UndoFailed").Warning(ex, "Workflow could not undo a step");
                    run.ErrorMessage += $" Undo failed: {ex.Message}";
                }
            }
        }
        // shortcut: steps before a pause are committed and cannot be undone when a later step fails, keep undos in the checkpoint when a step needs that
        if (paused is not null && checkpoint is not null && run.Status != WorkflowRunStatus.Failed)
        {
            await holds.CreateAsync(new WorkflowHold
            {
                WorkflowExecutionId = run.Id,
                NodeId = paused.Node.Id,
                StepName = Title(paused.Node),
                RowCount = paused.Inputs.Values.Sum(i => i.Items.Count),
                RequestJson = JsonSerializer.Serialize(request, JsonSerializerOptions.Web),
                Payload = checkpoint,
                CreatedAt = DateTime.UtcNow
            });
            run.Status = WorkflowRunStatus.Waiting;
            ExecutionLogContext.Event("Workflow.Waiting").Information("Waiting for approval at {NodeId}", paused.Node.Id);
            await runs.CompleteAsync(run);
            return run;
        }
        run.CompletedAt = DateTime.UtcNow;
        await runs.CompleteAsync(run);
        ExecutionLogContext.Event("Workflow.Completed").Information(
            "Workflow finished with {Status} in {DurationMs} ms across {StepCount} steps",
            run.Status, (long)(run.CompletedAt.Value - run.StartedAt).TotalMilliseconds, run.Nodes.Count);
        await notifications.SendWorkflowRunAsync(run, workflow.Name, CancellationToken.None);
        return run;
    }

    // Records a tool call as a run of its step. A failure is a warning, the model receives the error
    private async Task<NodeResult> RunToolAsync(WorkflowRunState state, NodeContext agent, WorkflowNode tool, WorkflowItems input, HiddenFields hidden, CancellationToken ct)
    {
        var pass = state.Passes.GetValueOrDefault(tool.Id);
        if (pass >= state.Workflow.MaxPasses)
            throw new NodeExecutionException($"Reached the limit of {state.Workflow.MaxPasses} passes");
        state.Passes[tool.Id] = pass + 1;
        using var scope = ExecutionLogContext.Node(tool, pass + 1);
        var inputs = new Dictionary<string, WorkflowItems> { [WorkflowPorts.Main] = input };
        var record = new NodeRun { WorkflowExecutionId = state.Run.Id, NodeId = tool.Id, Iteration = pass, StartedAt = DateTime.UtcNow, InputSampleJson = Sample(inputs, hidden) };
        await runs.SaveNodeAsync(record);
        try
        {
            var result = await invoker.InvokeAsync(agent.ForTool(tool, inputs, pass), ct);
            record.Status = result.RowsFailed ? WorkflowRunStatus.Warning : WorkflowRunStatus.Success;
            record.ErrorMessage = result.Warning;
            record.RowCount = result.Outputs.Values.Sum(o => o.Items.Count);
            record.OutputSampleJson = Sample(result.Outputs, hidden, tool.Type, result);
            return result;
        }
        catch (Exception ex)
        {
            record.Status = WorkflowRunStatus.Warning;
            record.ErrorMessage = ct.IsCancellationRequested ? "Stopped before it finished" : StepErrors.Message(ex);
            throw;
        }
        finally
        {
            record.CompletedAt = DateTime.UtcNow;
            state.Run.Nodes.Add(record);
            await runs.UpdateNodeAsync(record);
        }
    }

    // Call before the host starts: a decided run that still has its checkpoint was stopped
    public async Task ReleaseInterruptedAsync()
    {
        foreach (var hold in await holds.InterruptedAsync())
            await ReleaseAsync(hold);
    }

    private async Task ReleaseAsync(WorkflowHold hold)
    {
        try
        {
            foreach (var reserved in Enumerable.Reverse(checkpoints.Read(hold.Payload).Rows?.Reservations ?? []))
                await deltas.ReleaseAsync(reserved.Scope, reserved.Rows);
            await holds.ClearAsync(hold.Guid);
        }
        catch (Exception ex)
        {
            ExecutionLogContext.Event("Workflow.ReleaseFailed").Error(ex, "Workflow could not release the rows of an interrupted run");
        }
    }

    private static string Title(WorkflowNode node) => node.Name ?? WorkflowNodeCatalog.Catalog.Find(node.Type)?.Label ?? node.Id;

    private string WorkFolder(int runId) => Path.Combine(Path.GetTempPath(), Reef.Helpers.TempPaths.WorkflowRoot, $"{_folderKey}-{runId}");

    private static string Sample(Dictionary<string, WorkflowItems> outputs, HiddenFields hidden, string? nodeType = null, NodeResult? result = null) =>
        JsonSerializer.Serialize(outputs.ToDictionary(o => o.Key, o => new
        {
            o.Value.Columns,
            Items = SampleRows.Take(o.Value.Items, SampleCount, hidden),
            o.Value.Files,
            Total = o.Value.Items.Count,
            NodeType = nodeType,
            Activity = hidden.Any && result?.Activity is { } activity ? activity with { Preview = null } : result?.Activity,
            Groups = result is null ? null : SampleRows.Groups(result, o.Key, SampleCount, hidden),
            SplitColumn = o.Value.Split?.Column
        }), Json);

    // Partial inputs run when idle
    private static PendingNode? Next(LinkedList<PendingNode> pending, List<PendingNode> waiting)
    {
        if (pending.First is { } first)
        {
            pending.RemoveFirst();
            return first.Value;
        }
        if (waiting.Count == 0)
            return null;
        var partial = waiting[0];
        waiting.RemoveAt(0);
        return partial;
    }

    private static void Push(LinkedList<PendingNode> pending, List<PendingNode> children)
    {
        for (var i = children.Count - 1; i >= 0; i--)
            pending.AddFirst(children[i]);
    }

    private static List<PendingNode> Deliver(WorkflowGraph graph, string nodeId, Dictionary<string, WorkflowItems> outputs, List<PendingNode> waiting)
    {
        var children = new List<PendingNode>();
        foreach (var edge in graph.From(nodeId).Where(e => !AgentTools.IsToolEdge(e, graph.Nodes)))
        {
            var target = graph.Nodes[edge.To];
            if (!outputs.TryGetValue(edge.FromPort, out var items) || items.IsEmpty && graph.IsBackEdge(edge) && target.Type != WorkflowNodeCatalog.Loop)
                continue;
            var ports = graph.InputPorts(target.Id);
            if (ports.Length <= 1)
            {
                children.Add(new PendingNode(target, new() { [edge.ToPort] = items }));
                continue;
            }
            var slot = waiting.FirstOrDefault(w => w.Node.Id == target.Id && !w.Inputs.ContainsKey(edge.ToPort));
            if (slot is null)
                waiting.Add(slot = new PendingNode(target, new()));
            slot.Inputs[edge.ToPort] = items;
            if (ports.All(slot.Inputs.ContainsKey))
            {
                waiting.Remove(slot);
                children.Add(slot);
            }
        }
        return children;
    }

    private async Task SkipAsync(WorkflowExecution run, NodeRun record)
    {
        record.Status = WorkflowRunStatus.Skipped;
        record.CompletedAt = record.StartedAt;
        run.Nodes.Add(record);
        await runs.SaveNodeAsync(record);
    }

    private static bool SkipsWhenEmpty(WorkflowNode node) =>
        WorkflowNodeCatalog.Catalog.Find(node.Type) is not { RunsWhenEmpty: true } || NodeConfig.Flag(node.Config ?? new(), "SkipWhenEmpty");
}
