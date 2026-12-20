using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Reef.Core.Models;
using Serilog.Events;

namespace Reef.Core.Services;

public sealed class ApplicationLogReader(string path)
{
    public async Task<ApplicationLogPage> ReadAsync(
        int page, int pageSize, string? minimumLevel, string? level, string? search, CancellationToken ct)
    {
        page = Math.Max(1, page);
        if (pageSize is < 1 or > 500) pageSize = 100;
        var minimum = ParseLevel(minimumLevel);
        var exact = ParseLevel(level);
        var term = search?.Trim();
        var counts = new Dictionary<string, int>();
        var total = 0;
        var entries = new Queue<ApplicationLogEntry>();
        var file = LatestFile();
        if (file is not null)
        {
            await using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
            using var reader = new StreamReader(stream);
            await foreach (var entry in ReadEntriesAsync(reader, ct))
            {
                if (!string.IsNullOrWhiteSpace(minimumLevel) && (minimum is null || entry.Severity is null || entry.Severity < minimum)) continue;
                if (!string.IsNullOrEmpty(term) && !entry.Message.Contains(term, StringComparison.OrdinalIgnoreCase)
                    && entry.Details?.Contains(term, StringComparison.OrdinalIgnoreCase) != true) continue;

                var name = entry.Severity?.ToString() ?? "Unknown";
                counts[name] = counts.GetValueOrDefault(name) + 1;
                if (!string.IsNullOrWhiteSpace(level) && (exact is null || entry.Severity != exact)) continue;
                total++;
                // Keep only the newest events needed to reach the requested page
                entries.Enqueue(entry);
                if (entries.Count > (long)page * pageSize) entries.Dequeue();
            }
        }

        var pages = (int)Math.Ceiling(total / (double)pageSize);
        var take = (int)Math.Clamp(total - (long)(page - 1) * pageSize, 0, pageSize);
        var data = entries.Take(take).Reverse().ToArray();
        return new(file?.Name, data, page, pageSize, total, pages, counts);
    }

    private FileInfo? LatestFile()
    {
        var file = new FileInfo(path);
        if (file.Directory is not { Exists: true } directory) return null;
        var prefix = Path.GetFileNameWithoutExtension(file.Name);
        return directory.EnumerateFiles($"{prefix}*{file.Extension}")
            .Where(f => Path.GetFileNameWithoutExtension(f.Name).AsSpan(prefix.Length).IndexOfAnyExcept("0123456789_") < 0)
            .MaxBy(f => f.LastWriteTimeUtc);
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
            var start = line.IndexOf('[');
            var end = line.IndexOf(']', start + 1);
            if (start > 0 && end > start &&
                DateTimeOffset.TryParse(line.AsSpan(0, start), CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out _))
            {
                if (current is not null) yield return current with { Details = details.Length > 0 ? details.ToString() : null };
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
                yield return new(number, null, null, null, line, null);
            }
        }
        if (current is not null) yield return current with { Details = details.Length > 0 ? details.ToString() : null };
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
