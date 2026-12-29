using System.Text.Json;

namespace Reef.Core.Workflows.Models;

public record SyncStateFile
{
    public const string FormatName = "reef-smart-sync";
    public const int CurrentVersion = 1;

    public string? Format { get; init; }
    public int Version { get; init; }
    public SyncStateSettings? Settings { get; init; }
    // shortcut: an import holds every row in memory, read the body as a stream when files pass a few million rows
    public List<SyncStateRow?>? Rows { get; init; }

    public string? Problem(SyncStateSettings step, int columns)
    {
        if (Format != FormatName || Settings is null || Rows is null)
            return "This is not a Smart Sync file";
        if (Version != CurrentVersion)
            return $"Reef cannot read version {Version} of this file. Export it again with version {CurrentVersion}";
        if (Settings.Difference(step) is { } difference)
            return $"The file and this step use different {difference}. Change the step or choose another file";
        var keys = new HashSet<string>();
        for (var i = 0; i < Rows.Count; i++)
            if (Rows[i] is not { } row || !row.IsValid() || !keys.Add(row.Key!) || columns > 1 && !HasParts(row.Key!, columns))
                return $"Row {i + 1} of the file is incomplete or a duplicate";
        return null;
    }

    private static bool HasParts(string key, int columns)
    {
        try
        {
            return JsonSerializer.Deserialize<string[]>(key)?.Length == columns;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
