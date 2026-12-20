using System.Text.RegularExpressions;

namespace Reef.Core.Workflows.Engine;

public static class FileNames
{
    public static string Generate(string? template, string workflowName, string extension, string? splitKey = null)
    {
        var now = DateTime.UtcNow;
        if (string.IsNullOrWhiteSpace(template))
            return splitKey is null ? Default(workflowName, extension, now) : $"{Sanitize(workflowName)}_{Sanitize(splitKey)}.{extension}";
        return template
            .Replace("{profile}", Sanitize(workflowName), StringComparison.OrdinalIgnoreCase)
            .Replace("{workflow}", Sanitize(workflowName), StringComparison.OrdinalIgnoreCase)
            .Replace("{splitkey}", Sanitize(splitKey ?? ""), StringComparison.OrdinalIgnoreCase)
            .Replace("{timestamp}", now.ToString("yyyyMMdd_HHmmss"), StringComparison.OrdinalIgnoreCase)
            .Replace("{date}", now.ToString("yyyyMMdd"), StringComparison.OrdinalIgnoreCase)
            .Replace("{time}", now.ToString("HHmmss"), StringComparison.OrdinalIgnoreCase)
            .Replace("{guid}", Guid.NewGuid().ToString("N"), StringComparison.OrdinalIgnoreCase)
            .Replace("{format}", extension, StringComparison.OrdinalIgnoreCase);
    }

    // use a destination-safe name with a random suffix to avoid same-run collisions.
    private static string Default(string workflowName, string extension, DateTime now)
    {
        var name = Regex.Replace(workflowName, @"[^\w.-]+", "_");
        return $"{name[..Math.Min(name.Length, 80)]}_{now:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N")[..8]}.{extension}";
    }

    private static string Sanitize(string name) => string.Join("_", name.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries));
}
