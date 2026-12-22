using System.Text.Json.Serialization;

namespace Reef.Core.Nodes.Models;

public record NodeFieldOption(string Value, string Label)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DisabledReason { get; init; }
}
