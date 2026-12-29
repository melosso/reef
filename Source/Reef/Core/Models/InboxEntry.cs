namespace Reef.Core.Models;

public sealed class InboxEntry
{
    public required string Guid { get; init; }
    public required string Kind { get; init; }
    public required string Title { get; init; }
    public required string From { get; init; }
    public string? Recipients { get; init; }
    public DateTime At { get; init; }
    public required string Status { get; init; }
    public bool Attachments { get; init; }
}
