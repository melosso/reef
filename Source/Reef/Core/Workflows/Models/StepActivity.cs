namespace Reef.Core.Workflows.Models;

public sealed record StepActivity(string Kind, long Count, string? Preview = null, bool Truncated = false)
{
    public static StepActivity Rendered(int count, string? text)
    {
        const int limit = 8192;
        if (text is null || text.Length <= limit)
            return new("rendered", count, text);
        var end = char.IsHighSurrogate(text[limit - 1]) ? limit - 1 : limit;
        return new("rendered", count, text[..end], true);
    }

    public static StepActivity? Combine(IReadOnlyList<NodeResult> results)
    {
        var first = results[0].Activity;
        if (first is null || results.Any(r => r.Activity?.Kind != first.Kind))
            return null;
        return first with { Count = results.Sum(r => r.Activity!.Count) };
    }
}
