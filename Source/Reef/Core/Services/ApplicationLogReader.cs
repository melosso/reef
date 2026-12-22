using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Reef.Core.PublicIds;
using Reef.Core.Models;
using Serilog.Events;

namespace Reef.Core.Services;

public sealed class ApplicationLogReader(string path)
{
    public async Task<ApplicationLogPage> ReadAsync(
        int page, int pageSize, string? minimumLevel, string? level, string? search, CancellationToken ct, ApplicationLogFilter? filter = null)
    {
        page = Math.Max(1, page);
        if (pageSize is < 1 or > 500) pageSize = 100;
        var minimum = ParseLevel(minimumLevel);
        var exact = ParseLevel(level);
        var term = search?.Trim();
        var counts = new Dictionary<string, int>();
        var total = 0;
        var entries = new Queue<ApplicationLogEntry>();
        var files = Files();
        var since = filter?.Hours is > 0 ? DateTimeOffset.UtcNow.AddHours(-filter.Hours.Value) : DateTimeOffset.MinValue;
        var latestOnly = filter?.Hours is null && filter?.ExecutionId is null && filter?.WorkflowId is null;
        foreach (var file in latestOnly ? files.TakeLast(1) : files)
        {
            if (file.LastWriteTimeUtc < since.UtcDateTime || !file.Exists) continue;
            await using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
            using var reader = new StreamReader(stream);
            await foreach (var entry in ReadEntriesAsync(reader, ct))
            {
                if (filter?.WorkflowId is { } workflow && entry.WorkflowId != workflow) continue;
                if (filter?.ExecutionId is { } run && entry.ExecutionId != run) continue;
                if (since != DateTimeOffset.MinValue && (!DateTimeOffset.TryParse(entry.Timestamp, CultureInfo.InvariantCulture,
                        DateTimeStyles.AllowWhiteSpaces, out var time) || time < since)) continue;
                if (!string.IsNullOrWhiteSpace(minimumLevel) && (minimum is null || entry.Severity is null || entry.Severity < minimum)) continue;
                if (!string.IsNullOrEmpty(term) && !entry.Message.Contains(term, StringComparison.OrdinalIgnoreCase)
                    && entry.Details?.Contains(term, StringComparison.OrdinalIgnoreCase) != true) continue;

                var name = entry.Severity?.ToString() ?? "Unknown";
                counts[name] = counts.GetValueOrDefault(name) + 1;
                if (!string.IsNullOrWhiteSpace(level) && (exact is null || entry.Severity != exact)) continue;
                total++;
                // Keep only the newest events needed to reach the requested page
                entries.Enqueue(entry with { FileName = file.Name });
                if (entries.Count > (long)page * pageSize) entries.Dequeue();
            }
        }

        var pages = (int)Math.Ceiling(total / (double)pageSize);
        var take = (int)Math.Clamp(total - (long)(page - 1) * pageSize, 0, pageSize);
        var data = entries.Take(take).Reverse().ToArray();
        return new(latestOnly || files.Length == 1 ? files.LastOrDefault()?.Name : null, data, page, pageSize, total, pages, counts);
    }

    private FileInfo[] Files()
    {
        var file = new FileInfo(path);
        if (file.Directory is not { Exists: true } directory) return [];
        var prefix = Path.GetFileNameWithoutExtension(file.Name);
        return directory.EnumerateFiles($"{prefix}*{file.Extension}")
            .Where(f => Path.GetFileNameWithoutExtension(f.Name).AsSpan(prefix.Length).IndexOfAnyExcept("0123456789_") < 0)
            .OrderBy(f => f.LastWriteTimeUtc).ThenBy(f => f.Name, StringComparer.Ordinal).ToArray();
    }

    private static async IAsyncEnumerable<ApplicationLogEntry> ReadEntriesAsync(
        StreamReader reader, [EnumeratorCancellation] CancellationToken ct)
    {
        ApplicationLogEntry? current = null;
        var details = new StringBuilder();
        var number = 0;
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            number++;
            if (line.StartsWith('{'))
            {
                if (current is not null) yield return Legacy(current, details);
                current = null;
                details.Clear();
                if (Structured(line, number) is { } entry) yield return entry;
                continue;
            }
            var start = line.IndexOf('[');
            var end = line.IndexOf(']', start + 1);
            if (start > 0 && end > start &&
                DateTimeOffset.TryParse(line.AsSpan(0, start), CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out _))
            {
                if (current is not null) yield return Legacy(current, details);
                details.Clear();
                var code = line[(start + 1)..end].Trim();
                current = new(number, line[..start].Trim(), code, ParseLevel(code), line[(end + 1)..].Trim(), null);
            }
            else if (current is not null)
            {
                if (details.Length > 0) details.AppendLine();
                details.Append(line);
            }
            else if (!string.IsNullOrWhiteSpace(line))
            {
                yield return new(number, null, null, null, SafeLogSink.Scrub(line), null);
            }
        }
        if (current is not null) yield return Legacy(current, details);
    }

    private static ApplicationLogEntry Legacy(ApplicationLogEntry entry, StringBuilder details)
    {
        var message = SafeLogSink.Scrub(entry.Message);
        return entry with
        {
            Message = message,
            Details = message == entry.Message && details.Length > 0 ? SafeLogSink.Scrub(details.ToString()) : null
        };
    }

    private static ApplicationLogEntry? Structured(string line, int number)
    {
        try
        {
            using var json = JsonDocument.Parse(line);
            var root = json.RootElement;
            string? Text(string key) => root.TryGetProperty(key, out var field) && field.ValueKind == JsonValueKind.String ? field.GetString() : null;
            if (Text("@t") is not { } timestamp || Text("@m") is not { } message) return null;
            var level = Text("@l") ?? "Information";
            var details = new StringBuilder();
            foreach (var property in root.EnumerateObject())
            {
                if (property.Name is "@t" or "@m" or "@l" or "@i" or "RunTag" or "NodeTag") continue;
                if (details.Length > 0) details.AppendLine();
                details.Append(property.Name).Append(" = ").Append(SafeLogSink.IsSensitive(property.Name) ? "[redacted]" : SafeLogSink.Scrub(property.Value.ToString()));
            }
            var workflow = Text("WorkflowId");
            var run = Text("ExecutionId");
            return new(number, timestamp, level, ParseLevel(level), SafeLogSink.Scrub(message),
                details.Length > 0 ? details.ToString() : null, WorkflowId: PublicIdMap.IsUlid(workflow) ? workflow : null,
                ExecutionId: PublicIdMap.IsUlid(run) ? run : null, EventName: Text("EventName"), NodeId: Text("NodeId"));
        }
        catch (JsonException)
        {
            // The writer may still be appending the last event
            return null;
        }
    }

    private static LogEventLevel? ParseLevel(string? level) => level?.Trim().ToUpperInvariant() switch
    {
        "VRB" or "VERBOSE" => LogEventLevel.Verbose,
        "DBG" or "DEBUG" => LogEventLevel.Debug,
        "INF" or "INFORMATION" => LogEventLevel.Information,
        "WRN" or "WARNING" => LogEventLevel.Warning,
        "ERR" or "ERROR" => LogEventLevel.Error,
        "FTL" or "FATAL" => LogEventLevel.Fatal,
        _ => null
    };
}
