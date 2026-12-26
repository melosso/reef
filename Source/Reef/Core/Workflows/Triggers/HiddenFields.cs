using Reef.Core.Workflows.Catalogs;
using Reef.Core.Workflows.Engine;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Triggers;

// Masks the fields a trigger lists as hidden
public sealed class HiddenFields
{
    public const string Mask = "[hidden]";
    private const string Body = "body.";
    public static readonly HiddenFields None = new([]);
    private readonly HashSet<string> _paths;

    private HiddenFields(IEnumerable<string> paths) => _paths = new(paths, StringComparer.OrdinalIgnoreCase);

    public bool Any => _paths.Count > 0;

    public static HiddenFields Of(WorkflowDocument workflow, string triggerNodeId) =>
        workflow.Nodes.FirstOrDefault(n => n.Id == triggerNodeId)?.Config is { } config ? new(WebhookSettings.List(config, WorkflowNodeCatalog.RedactFields)) : None;

    public Dictionary<string, object?> Apply(Dictionary<string, object?> row) => Any ? (Dictionary<string, object?>)Apply(row, "")! : row;

    public object? Apply(object? value, string path) => value switch
    {
        IDictionary<string, object?> map => map.ToDictionary(e => e.Key, e =>
        {
            var key = path.Length == 0 ? e.Key : $"{path}.{e.Key}";
            return IsHidden(key) ? Mask : Apply(e.Value, key);
        }),
        List<object?> list => list.Select(item => Apply(item, path)).ToList(),
        _ => value
    };

    private bool IsHidden(string path) =>
        _paths.Contains(path) || path.Equals(TriggerRequestReader.RawBody, StringComparison.OrdinalIgnoreCase)
        || path.StartsWith(Body, StringComparison.OrdinalIgnoreCase) && _paths.Contains(path[Body.Length..]);
}
