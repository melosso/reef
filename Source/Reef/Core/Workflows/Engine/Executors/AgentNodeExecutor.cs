using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;
using Reef.Core.Agents;
using Reef.Core.Secrets;
using Reef.Core.Services;
using Reef.Core.Workflows.Catalogs;
using Reef.Core.Workflows.Exceptions;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Engine.Executors;

public class AgentNodeExecutor(SecretService secrets, ModelClients models) : INodeExecutor
{
    public const int DefaultIterations = 10;
    public const int DefaultTimeout = 300;
    public const int MaxIterations = 100;
    public const int MaxTimeout = 900;
    private const int MaxRunning = 8;
    private const int MaxResultLength = 50_000;
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static readonly SemaphoreSlim Running = new(MaxRunning);

    public IReadOnlyCollection<string> Types { get; } = [WorkflowNodeCatalog.Agent];

    public async Task<NodeResult> ExecuteAsync(NodeContext context, CancellationToken ct)
    {
        var config = context.Config;
        var secret = await secrets.RevealAsync(NodeConfig.Id(config, "SecretId"), ct) ?? throw new NodeExecutionException("Secret not found");
        var provider = ModelProviders.Find(secret.Host, NodeConfig.Text(config, "Provider"), NodeConfig.Text(config, "Path"));
        var timeout = Number(config, "TimeoutSeconds", DefaultTimeout, MaxTimeout);
        await Running.WaitAsync(ct);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(timeout));
        try
        {
            using var client = models.Chat(secret, provider, NodeConfig.Text(config, "Model").Trim(), TimeSpan.FromSeconds(timeout));
            return await AnswerAsync(client, context, limit.Token);
        }
        catch (Exception) when (limit.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            throw new NodeExecutionException($"Timeout after {timeout} s");
        }
        catch (Exception ex) when (ex is not NodeExecutionException and not OperationCanceledException)
        {
            // Some providers repeat the key in the error
            throw new NodeExecutionException($"Model request failed: {ex.Message.Replace(secret.Value, WorkflowSecrets.Masked)}");
        }
        finally
        {
            Running.Release();
        }
    }

    private static async Task<NodeResult> AnswerAsync(IChatClient client, NodeContext context, CancellationToken ct)
    {
        var config = context.Config;
        var tools = AgentTools.Declare(AgentTools.Of(context.Workflow, context.Node.Id));
        var options = new ChatOptions { Tools = [.. tools.Values.Select(t => t.Tool)] };
        var messages = new List<ChatMessage>();
        var columns = AnswerColumns.Of(config);
        var instructions = NodeConfig.Text(config, "Instructions");
        if (columns.Count > 0)
        {
            var schema = AnswerColumns.Schema(columns);
            options.ResponseFormat = ChatResponseFormat.ForJsonSchema(schema, "answer");
            // Some servers ignore the response format
            instructions = $"{instructions}\n\nAnswer with one JSON object that matches this JSON schema. Use null for unknown values.\n{schema.GetRawText()}".Trim();
        }
        if (instructions.Length > 0)
            messages.Add(new(ChatRole.System, instructions));
        messages.Add(new(ChatRole.User, NodeConfig.Text(config, "Prompt")));

        var steps = new List<object?>();
        var commits = new List<Func<Task>>();
        var problem = "";
        var (iterations, input, output) = (Number(config, "MaxIterations", DefaultIterations, MaxIterations), 0L, 0L);
        for (var iteration = 1; iteration <= iterations; iteration++)
        {
            var response = await client.GetResponseAsync(messages, options, ct);
            input += response.Usage?.InputTokenCount ?? 0;
            output += response.Usage?.OutputTokenCount ?? 0;
            ExecutionLogContext.Event("Agent.Response").Information("Iteration {Iteration} finished with {InputTokens} input and {OutputTokens} output tokens in total", iteration, input, output);
            // The input of a cut-off tool call can be incomplete
            if (response.FinishReason == ChatFinishReason.Length)
                throw new NodeExecutionException("The reply exceeds the output limit of the model");
            if (response.FinishReason is { } reason && (reason == ChatFinishReason.ContentFilter || reason.Value == "refusal"))
                throw new NodeExecutionException("The model refused the request");
            // The reply does not match the schema and its tool calls are not safe to run
            if (response.FinishReason?.Value == "schema_enforcement_failed")
                continue;

            messages.AddRange(response.Messages);
            var calls = response.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>().ToList();
            if (calls.Count == 0)
            {
                (var row, problem) = columns.Count == 0 ? (new() { ["output"] = response.Text }, "") : AnswerColumns.Read(response.Text, columns);
                if (row is null)
                {
                    messages.Add(new(ChatRole.User, $"Error: {problem}. Answer again with the JSON object only"));
                    continue;
                }
                if (NodeConfig.Flag(config, "IncludeSteps"))
                    row["steps"] = steps;
                context.Origins.Link(row, [.. context.Input.Items]);
                return NodeResult.Main(context.Input.WithRows([row], AnswerColumns.Typed(row, columns))) with { OnRunSuccess = commits.Count == 0 ? null : () => CommitAsync(commits) };
            }

            var results = new List<AIContent>();
            foreach (var call in calls)
            {
                var (values, result, failed) = await CallAsync(call);
                results.Add(new FunctionResultContent(call.CallId, result) { Exception = failed ? new NodeExecutionException(result) : null });
                steps.Add(new Dictionary<string, object?> { ["tool"] = call.Name, ["input"] = values, ["output"] = result });
            }
            messages.Add(new(ChatRole.Tool, results));
        }
        throw new NodeExecutionException($"No answer after {iterations} iterations{(problem.Length > 0 ? $": {problem}" : "")}. Increase Maximum iterations");

        async Task<(Dictionary<string, object?> Values, string Result, bool Failed)> CallAsync(FunctionCallContent call)
        {
            var values = new Dictionary<string, object?>();
            if (!tools.TryGetValue(call.Name, out var tool))
                return (values, $"Error: unknown tool {call.Name}", true);
            if (call.Exception is not null)
                return (values, "Error: the tool input is not valid JSON", true);
            try
            {
                values = Arguments(call);
                var made = await context.RunTool!(tool.Node, WorkflowItems.FromRows([values]), ct);
                if (made.OnRunSuccess is { } commit)
                    commits.Add(commit);
                return (values, made.Error is { } error ? $"Error: {error}" : Text(made), made.Error is not null);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                return (values, $"Error: {StepErrors.Message(ex)}", true);
            }
        }
    }

    private static Dictionary<string, object?> Arguments(FunctionCallContent call) =>
        call.Arguments?.ToDictionary(a => a.Key, a => a.Value is JsonElement value ? JsonItems.Value(value) : a.Value) ?? [];

    private static string Text(NodeResult result)
    {
        var made = result.Outputs.GetValueOrDefault(WorkflowPorts.Main) ?? new WorkflowItems();
        var text = JsonSerializer.Serialize(made.Items, Json);
        if (made.Files.Count > 0)
            text += $"\nFiles: {string.Join(", ", made.Files.Select(f => f.Name))}";
        if (result.Warning is { } warning)
            text += $"\nWarning: {warning}";
        return text.Length <= MaxResultLength ? text : $"{text[..MaxResultLength]}\nTruncated: the result has {made.Items.Count} rows and {text.Length} characters";
    }

    private static async Task CommitAsync(List<Func<Task>> commits)
    {
        foreach (var commit in commits)
            await commit();
    }

    private static int Number(JsonObject config, string key, int fallback, int maximum) =>
        int.TryParse(NodeConfig.Text(config, key), out var value) && value > 0 ? Math.Min(value, maximum) : fallback;
}
