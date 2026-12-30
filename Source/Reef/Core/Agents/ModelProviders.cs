using Reef.Core.Agents.Models;

namespace Reef.Core.Agents;

// API format and base path per host. Other hosts use the OpenAI format
public static class ModelProviders
{
    public const string Anthropic = "Anthropic";
    public const string OpenAi = "OpenAI";
    private const string DefaultPath = "/v1";
    // Default ports of Ollama and LM Studio
    private static readonly int[] LocalPorts = [11434, 1234];

    private static readonly Dictionary<string, string> Paths = new(StringComparer.OrdinalIgnoreCase)
    {
        ["api.openai.com"] = DefaultPath,
        ["openrouter.ai"] = "/api/v1",
        ["api.groq.com"] = "/openai/v1",
        ["api.mistral.ai"] = DefaultPath,
        ["api.deepseek.com"] = DefaultPath,
        ["api.x.ai"] = DefaultPath,
        ["generativelanguage.googleapis.com"] = "/v1beta/openai"
    };

    public static ModelProvider Find(string origin)
    {
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri))
            return new(false, false, DefaultPath);
        if (uri.Host.Equals("api.anthropic.com", StringComparison.OrdinalIgnoreCase))
            return new(true, true, "");
        if (Paths.TryGetValue(uri.Host, out var path))
            return new(true, false, path);
        if (uri.Host.EndsWith(".openai.azure.com", StringComparison.OrdinalIgnoreCase))
            return new(true, false, "/openai/v1");
        return new(LocalPorts.Contains(uri.Port), false, DefaultPath);
    }

    public static ModelProvider Find(string origin, string format, string path)
    {
        var found = Find(origin);
        var anthropic = format.Length == 0 ? found.Anthropic : format == Anthropic;
        return new(found.Known, anthropic, path.Length > 0 ? $"/{path.Trim('/')}" : anthropic == found.Anthropic ? found.Path : anthropic ? "" : DefaultPath);
    }
}
