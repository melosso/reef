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

    public static IReadOnlyList<ModelEndpoint> Endpoints { get; } =
    [
        new("Anthropic", "https://api.anthropic.com", ""),
        new("DeepSeek", "https://api.deepseek.com", DefaultPath),
        new("Google Gemini", "https://generativelanguage.googleapis.com", "/v1beta/openai"),
        new("Groq", "https://api.groq.com", "/openai/v1"),
        new("Mistral", "https://api.mistral.ai", DefaultPath),
        new("OpenAI", "https://api.openai.com", DefaultPath),
        new("OpenRouter", "https://openrouter.ai", "/api/v1"),
        new("Venice", "https://api.venice.ai", "/api/v1"),
        new("xAI", "https://api.x.ai", DefaultPath),
        new("Ollama", "http://localhost:11434", DefaultPath, Local: true),
        new("LM Studio", "http://localhost:1234", DefaultPath, Local: true)
    ];

    private static readonly Dictionary<string, string> Paths =
        Endpoints.Where(e => !e.Local).ToDictionary(e => new Uri(e.Host).Host, e => e.Path, StringComparer.OrdinalIgnoreCase);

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
