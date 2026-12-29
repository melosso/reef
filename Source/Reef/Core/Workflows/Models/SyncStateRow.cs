using System.Globalization;

namespace Reef.Core.Workflows.Models;

public record SyncStateRow
{
    public string? Key { get; init; }
    public string? Hash { get; init; }
    public string? FirstSeenAt { get; init; }
    public string? LastSeenAt { get; init; }
    public string? DeletedAt { get; init; }

    public bool IsValid() => !string.IsNullOrEmpty(Hash) && Key is not null && IsDate(FirstSeenAt) && IsDate(LastSeenAt) && (DeletedAt is null || IsDate(DeletedAt));

    private static bool IsDate(string? text) => DateTime.TryParseExact(text, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
}
