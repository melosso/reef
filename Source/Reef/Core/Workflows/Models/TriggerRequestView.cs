namespace Reef.Core.Workflows.Models;

public sealed record TriggerRequestView(DateTime ReceivedAt, string? ContentType, long Size, Dictionary<string, string> Headers, Dictionary<string, string> Query,
    string Format, string? Text, bool Truncated, bool HasHidden, int Attempts);
