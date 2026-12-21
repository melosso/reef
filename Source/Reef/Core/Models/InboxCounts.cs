namespace Reef.Core.Models;

public sealed class InboxCounts
{
    public int Pending { get; init; }
    public int Approved { get; init; }
    public int History { get; init; }
}
