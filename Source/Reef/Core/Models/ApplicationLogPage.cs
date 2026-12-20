namespace Reef.Core.Models;

public sealed record ApplicationLogPage(
    string? FileName, ApplicationLogEntry[] Data, int Page, int PageSize, int TotalCount, int TotalPages,
    Dictionary<string, int> Counts);
