namespace Reef.Core.Mcp.Models;

public sealed record McpSettings
{
    public int Revision { get; init; }
    public bool Enabled { get; init; }
    public bool ShareNewWorkflows { get; init; }
    public bool AllowDrafts { get; init; }
    public bool AllowCode { get; init; }
    // Setting name up to v0.9.7
    public bool AllowScripts { init => AllowCode |= value; }
    public Dictionary<string, bool> Workflows { get; init; } = [];
    // Lets clients add preferences, reading is always on. The name matches saved settings
    public bool SharePreferences { get; init; }
    public string[] Preferences { get; init; } = [];
    public Dictionary<string, string> Skills { get; init; } = [];

    public bool Shares(string id) => Workflows.GetValueOrDefault(id.ToUpperInvariant(), ShareNewWorkflows);
}
