using System.Text.Json;

namespace Reef.Core.Sources;

public sealed record HttpParameter(string? Name, JsonElement Value)
{
    public string Text => Value.ValueKind switch
    {
        JsonValueKind.String => Value.GetString()!,
        JsonValueKind.Null or JsonValueKind.Undefined => "",
        _ => Value.GetRawText()
    };
}
