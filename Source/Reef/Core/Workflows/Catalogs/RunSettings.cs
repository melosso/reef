using System.Text.Json.Nodes;
using Reef.Core.Nodes;
using Reef.Core.Nodes.Exceptions;
using Reef.Core.Nodes.Models;
using Reef.Core.Workflows.Engine;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Catalogs;

public static class RunSettings
{
    public const string AlwaysOutput = "AlwaysOutput";
    public const string ExecuteOnce = "ExecuteOnce";
    public const string RetryOnFail = "RetryOnFail";
    public const string MaxTries = "MaxTries";
    public const string RetryWaitMs = "RetryWaitMs";
    private const int DefaultTries = 3;
    private const int DefaultWaitMs = 1000;

    // Settings every step shares, listed after its own fields
    public static WorkflowNodeDefinition AddTo(WorkflowNodeDefinition definition)
    {
        if (definition.Group == WorkflowNodeGroups.Triggers || definition.Type == WorkflowNodeCatalog.Loop)
            return definition;
        var onError = definition.Fields.Find(f => f.Key == StepErrors.Key) ?? OnError(definition.Outputs is [WorkflowPorts.Main]);
        List<NodeField> shared = definition.Type == WorkflowNodeCatalog.Approval ? [] :
        [
            new() { Key = AlwaysOutput, RunSetting = true, Label = "Always output data", Kind = NodeFieldKinds.Bool,
                Tooltip = "Passes on one empty row when the step returns nothing, so the next steps still run" },
            // One row would make Smart Sync mark every other row as deleted
            .. definition.Type == WorkflowNodeCatalog.SmartSync ? Array.Empty<NodeField>() :
            [
                new() { Key = ExecuteOnce, RunSetting = true, Label = "Execute once", Kind = NodeFieldKinds.Bool, Tooltip = "Runs with the first row only, the other rows are dropped" }
            ],
            new() { Key = RetryOnFail, RunSetting = true, Label = "Retry on fail", Kind = NodeFieldKinds.Bool,
                Tooltip = "Runs the whole step again when it fails. Work it finished before the error is repeated" },
            new() { Key = MaxTries, RunSetting = true, Label = "Max tries", Kind = NodeFieldKinds.Number, Default = DefaultTries, ShowWhen = new(RetryOnFail, ["true"]) },
            new() { Key = RetryWaitMs, RunSetting = true, Label = "Wait between tries in ms", Kind = NodeFieldKinds.Number, Default = DefaultWaitMs, ShowWhen = new(RetryOnFail, ["true"]) }
        ];
        var own = definition.Fields.Where(f => f.Key != StepErrors.Key).ToList();
        return definition with { Fields = [.. own.Where(f => !f.RunSetting), .. own.Where(f => f.RunSetting), .. shared, onError] };
    }

    // Failed rows must not follow a branch, so branching steps cannot continue on the regular output
    public static NodeField OnError(bool canContinue = true) =>
        new()
        {
            Key = StepErrors.Key,
            RunSetting = true,
            Label = "On error",
            Kind = NodeFieldKinds.Select,
            Default = StepErrors.Stop,
            Tooltip = canContinue
                ? "Continue passes failed rows on with an error field. The error output sends them down their own path"
                : "The error output sends failed rows down their own path, with an error field",
            Options =
            [
                new(StepErrors.Stop, "Stop workflow"),
                .. canContinue ? [new NodeFieldOption(StepErrors.Continue, "Continue")] : Array.Empty<NodeFieldOption>(),
                new(StepErrors.ErrorOutput, "Continue (using error output)")
            ]
        };

    public static (int Tries, int WaitMs) Retry(JsonObject config) =>
        NodeConfig.Flag(config, RetryOnFail) ? (Number(config, MaxTries, DefaultTries), Number(config, RetryWaitMs, DefaultWaitMs)) : (1, 0);

    public static void Validate(JsonObject config, string nodeId, string owner, List<NodeError> errors)
    {
        var (tries, wait) = Retry(config);
        if (tries is < 1 or > 10)
            errors.Add(new($"{owner}: Max tries must be between 1 and 10", nodeId, MaxTries));
        if (wait is < 0 or > 60_000)
            errors.Add(new($"{owner}: Wait between tries must be between 0 and 60000 ms", nodeId, RetryWaitMs));
    }

    private static int Number(JsonObject config, string key, int fallback) =>
        NodeConfig.Text(config, key) is { Length: > 0 } text ? int.TryParse(text, out var number) ? number : -1 : fallback;
}
