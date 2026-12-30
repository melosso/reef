using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Reef.Core.Mcp;

public sealed class McpContextTools(McpSettingsStore store)
{
    [McpServerTool(Name = "get_context", ReadOnly = true), Description("List available skills and shared instance preferences.")]
    public async Task<object> GetContext(CancellationToken ct)
    {
        var settings = await store.ReadAsync(ct);
        return new { skills = settings.Skills.Keys.Prepend(McpSkills.BuiltInName), preferences = settings.Preferences };
    }

    [McpServerResource(UriTemplate = "skill://reef/{name}/SKILL.md", MimeType = "text/markdown")]
    [McpServerTool(Name = "load_skill", ReadOnly = true), Description("Read the SKILL.md document for a named skill.")]
    public async Task<string> LoadSkill(string name, CancellationToken ct) =>
        name == McpSkills.BuiltInName ? McpSkills.BuiltIn : (await store.ReadAsync(ct)).Skills.GetValueOrDefault(name)
            ?? throw new McpException("Unknown skill");

    [McpServerTool(Name = "add_preference"), Description("Save an instance-wide preference when requested by the user.")]
    public async Task<string> AddPreference(string preference, CancellationToken ct)
    {
        var settings = await store.ReadAsync(ct);
        if (!settings.SharePreferences)
            throw new McpException("Add preferences is turned off. An administrator can turn it on in Admin, MCP");
        if (string.IsNullOrWhiteSpace(preference) || preference.Length > 2000 || settings.Preferences.Length >= 100)
            throw new McpException("Enter a preference of 1 to 2000 characters. An instance can store 100 preferences.");
        if (!settings.Preferences.Contains(preference) &&
            await store.SaveAsync(settings with { Preferences = [.. settings.Preferences, preference] }, ct) is null)
            throw new McpException("Context changed. Retry the request.");
        return "Preference saved";
    }
}
