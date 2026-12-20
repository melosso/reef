using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Reef.Helpers;

namespace Reef.Core.Mcp;

public static class McpSkillDiscovery
{
    public static void Configure(McpServerOptions options)
    {
        options.ServerInfo = new() { Name = "Reef", Version = AppVersion.Current };
        options.Capabilities ??= new();
        options.Capabilities.Extensions = new Dictionary<string, object>
        {
            ["io.modelcontextprotocol/skills"] = new JsonObject()
        };
#pragma warning disable MCPEXP002
        options.RequestHandlers =
        [
            new() { Method = "skills/list", Handler = async (request, ct) =>
            {
                var documents = await Documents(request.Services!, ct);
                return JsonSerializer.SerializeToNode(new { resultType = "complete", cacheScope = "public", ttlMs = 0,
                    skills = documents.Select(d => Entry(d.Key, d.Value)) });
            } },
            new() { Method = "skills/get", Handler = async (request, ct) =>
            {
                var documents = await Documents(request.Services!, ct);
                var uri = request.Params?["uri"]?.ToString();
                foreach (var (name, document) in documents)
                    if (uri == SkillUri(name))
                        return JsonSerializer.SerializeToNode(new { resultType = "complete", cacheScope = "public", ttlMs = 0, skill = Entry(name, document) });
                throw new McpProtocolException("Unknown skill URI", McpErrorCode.InvalidParams);
            } }
        ];
#pragma warning restore MCPEXP002
    }

    private static async Task<Dictionary<string, string>> Documents(IServiceProvider services, CancellationToken ct)
    {
        var settings = await services.GetRequiredService<McpSettingsStore>().ReadAsync(ct);
        settings.Skills.Add(McpSkills.BuiltInName, McpSkills.BuiltIn);
        return settings.Skills;
    }

    private static string SkillUri(string name) => $"skill://reef/{name}/SKILL.md";

    private static object Entry(string name, string document)
    {
        var uri = SkillUri(name);
        var bytes = Encoding.UTF8.GetBytes(document);
        var digest = "sha256:" + Convert.ToHexStringLower(SHA256.HashData(bytes));
        return new { uri, frontmatter = McpSkills.Frontmatter(document), resources = new[] { new { uri, digest, size = bytes.Length } } };
    }
}
