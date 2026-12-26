using Reef.Core.Workflows.Models;
using Reef.Core.Workflows.Triggers;

namespace Reef.Core.Workflows.Engine;

// Keeps run samples small for binary and long values
public static class SampleRows
{
    private const int MaxText = 500;

    public static IEnumerable<Dictionary<string, object?>> Take(IEnumerable<Dictionary<string, object?>> rows, int count, HiddenFields? hidden = null) =>
        rows.Take(count).Select(row => (hidden ?? HiddenFields.None).Apply(row).ToDictionary(c => c.Key, c => Shorten(c.Value)));

    public static object? Groups(NodeResult result, string port, int count, HiddenFields? hidden = null) =>
        port != WorkflowPorts.Main ? null : result.Groups?.ToDictionary(g => g.Key, g => new { g.Value.Columns, Items = Take(g.Value.Items, count, hidden), g.Value.Files, Total = g.Value.Items.Count });

    private static object? Shorten(object? value) => value switch
    {
        byte[] bytes => $"[binary {bytes.Length} bytes]",
        string text when text.Length > MaxText => string.Concat(text.AsSpan(0, MaxText), "…"),
        _ => value
    };
}
