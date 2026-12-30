using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Reef.Core.Nodes;
using Reef.Core.Nodes.Models;
using Reef.Core.Workflows.Exceptions;
using Reef.Core.Workflows.Models;
using Reef.Core.Ssh;
using Scriban;
using Scriban.Parsing;
using Scriban.Runtime;
using Scriban.Syntax;

namespace Reef.Core.Workflows.Engine;

public static partial class WorkflowExpressions
{
    private static readonly HashSet<string> TextKinds = [NodeFieldKinds.Text, NodeFieldKinds.Code, NodeFieldKinds.Textarea];
    private static readonly LexerOptions ScriptOnly = new() { Mode = ScriptMode.ScriptOnly };

    // Selects stay literal for privilege guard
    public static JsonObject Resolve(WorkflowNodeDefinition definition, JsonObject config, ExpressionScope scope)
    {
        JsonObject? resolved = null;
        foreach (var field in definition.Fields.Where(f => TextKinds.Contains(f.Kind) && !definition.SqlFields.Contains(f.Key) && !definition.RawFields.Contains(f.Key)))
        {
            if (ConfigPath.Get(config, field.Key) is not JsonValue value || value.GetValueKind() != JsonValueKind.String || value.GetValue<string>() is not { } text || !text.Contains("{{"))
                continue;
            resolved ??= config.DeepClone().AsObject();
            ConfigPath.Set(resolved, field.Key, JsonValue.Create(Run(Template.Parse(text), field.Label, scope, (t, c) => t.Render(c))));
        }
        foreach (var field in definition.Fields.Where(f => f.Kind == NodeFieldKinds.Table && !definition.RawFields.Contains(f.Key)))
        {
            if (ConfigPath.Get(config, field.Key) is not JsonArray rows || !rows.ToJsonString().Contains("{{"))
                continue;
            resolved ??= config.DeepClone().AsObject();
            foreach (var row in ((JsonArray)ConfigPath.Get(resolved, field.Key)!).OfType<JsonObject>())
            {
                foreach (var column in field.Columns!.Where(c => TextKinds.Contains(c.Kind)))
                {
                    if (row[column.Key] is JsonValue cell && cell.GetValueKind() == JsonValueKind.String && cell.GetValue<string>() is var text && text.Contains("{{"))
                        row[column.Key] = Run(Template.Parse(text), $"{field.Label} {column.Label}", scope, (t, c) => t.Render(c));
                }
            }
        }
        return resolved ?? config;
    }

    public static (string Sql, Dictionary<string, string> Parameters) Bind(string sql, ExpressionScope scope, string label)
    {
        var parameters = new Dictionary<string, string>();
        var bound = Block().Replace(sql, match =>
        {
            var name = $"@reef_p{parameters.Count}";
            var value = Run(Template.Parse(match.Groups[1].Value, lexerOptions: ScriptOnly), label, scope, (t, c) => t.Evaluate(c));
            parameters[name] = Text(value)!;
            return name;
        });
        return (bound, parameters);
    }

    public static string Shell(string command, ExpressionScope scope, string label) =>
        ShellText.Bind(command.ReplaceLineEndings("\n"), Block(), code => Text(Run(Template.Parse(code, lexerOptions: ScriptOnly), label, scope, (t, c) => t.Evaluate(c))) ?? "");

    // A lone expression keeps its type, mixed text becomes text
    public static object? Value(string text, string label, ExpressionScope scope) =>
        !text.Contains("{{") ? text
        : Block().Match(text.Trim()) is { Success: true } match && match.Length == text.Trim().Length ? Run(Template.Parse(match.Groups[1].Value, lexerOptions: ScriptOnly), label, scope, (t, c) => t.Evaluate(c))
        : Run(Template.Parse(text), label, scope, (t, c) => t.Render(c));

    // Null binds as sql null
    private static string? Text(object? value) => value is null ? null : RowValues.Text(value);

    private static T Run<T>(Template template, string label, ExpressionScope scope, Func<Template, TemplateContext, T> run)
    {
        if (template.HasErrors)
            throw new NodeExecutionException($"Expression in {label} is invalid: {string.Join("; ", template.Messages.Select(m => m.Message))}");
        try
        {
            return run(template, Context(scope));
        }
        catch (ScriptRuntimeException ex)
        {
            throw new NodeExecutionException($"Expression in {label} failed: {ex.OriginalMessage}");
        }
    }

    private static TemplateContext Context(ExpressionScope scope)
    {
        var nodes = new ScriptObject();
        foreach (var (id, outputs) in scope.Nodes)
        {
            var items = (outputs.GetValueOrDefault(WorkflowPorts.Main) ?? outputs.Values.FirstOrDefault(o => o.Items.Count > 0) ?? new WorkflowItems()).Items;
            nodes[id] = new StepOutput(span => Origin(id, scope, span)) { ["first"] = items.FirstOrDefault(), ["last"] = items.LastOrDefault(), ["items"] = items };
        }
        var globals = new ScriptObject
        {
            ["json"] = scope.Item,
            ["item_index"] = scope.ItemIndex,
            ["run_index"] = scope.RunIndex,
            ["now"] = DateTime.UtcNow,
            ["node"] = nodes,
            ["workflow"] = new ScriptObject { ["id"] = scope.Workflow.Id, ["name"] = scope.Workflow.Name, ["execution_id"] = scope.ExecutionId }
        };
        var context = new TemplateContext { StrictVariables = true, EnableRelaxedMemberAccess = true, LoopLimit = 10_000, RecursiveLimit = 50, LimitToString = 1_000_000, RegexTimeOut = TimeSpan.FromSeconds(1) };
        context.PushGlobal(globals);
        return context;
    }

    // A step that made new rows, or a merge of several, leaves no single row to read
    private static Dictionary<string, object?> Origin(string stepId, ExpressionScope scope, SourceSpan span)
    {
        var name = scope.Workflow.Nodes.FirstOrDefault(n => n.Id == stepId)?.Name is { Length: > 0 } title ? title : stepId;
        var rows = scope.Item is { } row ? scope.Origins?.From(stepId, row) ?? [] : [];
        return rows.Count switch
        {
            1 => rows[0],
            0 => throw new ScriptRuntimeException(span, $"this row does not come from a row of {name}. Use node.{stepId}.first or node.{stepId}.items"),
            _ => throw new ScriptRuntimeException(span, $"this row comes from {rows.Count} rows of {name}. Use node.{stepId}.items")
        };
    }

    public static bool ReadsItem(WorkflowDocument workflow) => workflow.Nodes.Any(n => n.Config is { } config && Item().IsMatch(config.ToJsonString()));

    [GeneratedRegex(@"item(?!s|_)")]
    private static partial Regex Item();

    [GeneratedRegex(@"\{\{(.+?)\}\}", RegexOptions.Singleline)]
    private static partial Regex Block();
}
