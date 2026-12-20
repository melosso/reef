using System.Text.RegularExpressions;
using System.Text.Json.Nodes;
using YamlDotNet.RepresentationModel;
using YamlDotNet.Core;

namespace Reef.Core.Mcp;

public static partial class McpSkills
{
    public const string BuiltInName = "reef-workflows";
    public static string BuiltIn { get; } = ReadBuiltIn();

    private static string ReadBuiltIn()
    {
        using var reader = new StreamReader(typeof(McpSkills).Assembly.GetManifestResourceStream("reef-workflows.SKILL.md")!);
        return reader.ReadToEnd();
    }

    public static string? NameOf(string? document) => Frontmatter(document)?["name"]?.GetValue<string>() is { } name && name != BuiltInName ? name : null;

    internal static JsonObject? Frontmatter(string? document)
    {
        if (document is null || document.Length > 32000)
            return null;
        var lines = document.ReplaceLineEndings("\n").Split('\n');
        var end = Array.IndexOf(lines, "---", 1);
        if (lines[0] != "---" || end < 1 || !lines.Skip(end + 1).Any(line => !string.IsNullOrWhiteSpace(line)))
            return null;
        try
        {
            var yaml = new YamlStream();
            yaml.Load(new StringReader(string.Join('\n', lines[1..end])));
            if (yaml.Documents.Count != 1 || yaml.Documents[0].RootNode is not YamlMappingNode fields ||
                !fields.Children.TryGetValue("name", out var value) || value is not YamlScalarNode { Value: { Length: > 0 and <= 64 } name } ||
                !SkillName().IsMatch(name) || !fields.Children.TryGetValue("description", out var description) ||
                description is not YamlScalarNode { Value: { Length: > 0 and <= 1024 } text } || string.IsNullOrWhiteSpace(text))
                return null;
            var result = new JsonObject();
            foreach (var (key, field) in fields)
            {
                if (key is not YamlScalarNode { Value: { } label }) return null;
                if (field is YamlScalarNode scalar)
                    result[label] = scalar.Value;
                else if (label == "metadata" && field is YamlMappingNode metadata)
                {
                    var values = new JsonObject();
                    foreach (var (k, v) in metadata)
                    {
                        if (k is not YamlScalarNode { Value: { } property } || v is not YamlScalarNode entry) return null;
                        values[property] = entry.Value;
                    }
                    result[label] = values;
                }
                else return null;
            }
            return result;
        }
        catch (YamlException)
        {
            return null;
        }
    }

    [GeneratedRegex(@"\A[a-z0-9]+(?:-[a-z0-9]+)*\z")]
    private static partial Regex SkillName();
}
