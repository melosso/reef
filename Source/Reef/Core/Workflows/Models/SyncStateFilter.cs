namespace Reef.Core.Workflows.Models;

public record SyncStateFilter(string? Scope, List<string>? Ids = null, DateTimeOffset? From = null, DateTimeOffset? To = null)
{
    public string? Problem() => Scope switch
    {
        SyncStateScope.All => null,
        SyncStateScope.Ids => Ids?.Any(i => !string.IsNullOrWhiteSpace(i)) == true ? null : "Enter at least one id",
        SyncStateScope.Dates when From is null && To is null => "Enter a from or to date",
        SyncStateScope.Dates => From > To ? "The from date must be before the to date" : null,
        _ => "Choose which rows to reset"
    };
}
