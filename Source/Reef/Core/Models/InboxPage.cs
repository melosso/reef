namespace Reef.Core.Models;

public sealed record InboxPage(IEnumerable<InboxEntry> Data, InboxCounts Counts, int Page, int PageSize, int TotalPages);
