using System.Text.Json;
using System.Text.Json.Nodes;

namespace Reef.Core.Sources;

// Dotted paths such as data.items or data.-1.id, a negative index counts from the end
public static class JsonPaths
{
    public static JsonElement Navigate(JsonElement root, string path)
    {
        if (!TryNavigate(root, path, out var found, out var missing))
            throw new KeyNotFoundException($"Path segment '{missing}' not found");
        return found;
    }

    // Empty when the path is missing or holds no text or number
    public static string Text(JsonElement root, string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !TryNavigate(root, path, out var found, out _))
            return "";
        return found.ValueKind switch
        {
            JsonValueKind.String => found.GetString()!,
            JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => found.GetRawText(),
            _ => ""
        };
    }

    public static string Set(string? json, IEnumerable<(string Path, string Value)> values)
    {
        JsonObject root;
        try
        {
            root = string.IsNullOrWhiteSpace(json) ? new JsonObject() : JsonNode.Parse(json) as JsonObject ?? throw new JsonException();
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("Pagination in the body needs a JSON object as body");
        }
        foreach (var (path, value) in values)
            Nodes.ConfigPath.Set(root, path, long.TryParse(value, out var number) && number.ToString() == value ? JsonValue.Create(number) : JsonValue.Create(value));
        return root.ToJsonString();
    }

    private static bool TryNavigate(JsonElement root, string path, out JsonElement found, out string missing)
    {
        path = path.StartsWith("$.") ? path[2..] : path.TrimStart('$');
        found = root;
        missing = "";
        foreach (var segment in path.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            missing = segment;
            if (found.ValueKind == JsonValueKind.Array && int.TryParse(segment, out var index))
            {
                index = index < 0 ? found.GetArrayLength() + index : index;
                if (index < 0 || index >= found.GetArrayLength())
                    return false;
                found = found[index];
            }
            else if (found.ValueKind != JsonValueKind.Object || !found.TryGetProperty(segment, out found))
                return false;
        }
        return true;
    }
}
