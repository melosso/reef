using System.Text;
using System.Text.Json;
using Reef.Core.Destinations;
using Reef.Core.Formatters;
using Reef.Core.Formatters.Models;
using Reef.Core.Models;
using Reef.Core.Parsers;
using Reef.Helpers;
using Reef.Legacy.Models;

namespace Reef.Core.Targets;

/// <summary>
/// Writes imported rows to a local file (CSV, JSON, or JSONL).; used when ImportProfile.TargetType = "LocalFile".
/// </summary>
public class LocalFileImportTarget : IImportTarget
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };
    private static Serilog.ILogger Log => Serilog.Log.ForContext<LocalFileImportTarget>();

    public async Task<ImportBatchResult> WriteBatchAsync(
        IReadOnlyList<Dictionary<string, object?>> rows,
        ImportWriteContext context,
        CancellationToken ct = default)
    {
        if (!rows.Any()) return new ImportBatchResult();

        var path = context.TargetFilePath
            ?? throw new InvalidOperationException("LocalFileImportTarget: TargetFilePath is not configured");

        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");

        bool append = context.TargetWriteMode?.Equals("Append", StringComparison.OrdinalIgnoreCase) == true;
        var format = ResolveFormat(context.TargetFormat, path);

        await (format switch
        {
            "JSON" => WriteJsonAsync(path, rows, append, ct),
            "JSONL" => WriteJsonLinesAsync(path, rows, append, ct),
            _ => WriteCsvAsync(path, rows, append, context.Csv, ct)
        });

        Log.Debug("LocalFileImportTarget: wrote {Count} rows to {Path} ({Format})", rows.Count, path, format);

        return new ImportBatchResult { RowsInserted = rows.Count };
    }

    public async Task<ImportBatchResult> FullReplaceAsync(
        List<Dictionary<string, object?>> rows,
        ImportWriteContext context,
        CancellationToken ct = default)
    {
        var path = context.TargetFilePath
            ?? throw new InvalidOperationException("LocalFileImportTarget: TargetFilePath is not configured");

        // Full replace = always overwrite
        var overwriteCtx = new ImportWriteContext
        {
            TargetType = context.TargetType,
            TargetFilePath = path,
            TargetFormat = context.TargetFormat,
            TargetWriteMode = "Overwrite",
            Csv = context.Csv
        };

        return await WriteBatchAsync(rows, overwriteCtx, ct);
    }

    public Task<int> ApplyDeletesAsync(
        IReadOnlyList<string> deletedReefIds,
        string reefIdColumn,
        ImportProfile profile,
        ImportWriteContext context,
        CancellationToken ct = default)
    {
        // File targets do not support row-level deletes
        Log.Warning("LocalFileImportTarget: ApplyDeletesAsync not supported for file targets");
        return Task.FromResult(0);
    }

    public Task<List<TargetColumnInfo>> GetTableSchemaAsync(
        Connection connection,
        string tableName,
        CancellationToken ct = default)
    {
        // No schema for file targets
        return Task.FromResult(new List<TargetColumnInfo>());
    }

    public Task<(bool Success, string? Message)> TestAsync(
        Connection connection,
        string tableName,
        CancellationToken ct = default)
    {
        // tableName is used as the file path for LocalFile targets
        if (string.IsNullOrWhiteSpace(tableName))
            return Task.FromResult((false, (string?)"No file path configured"));

        try
        {
            var dir = Path.GetDirectoryName(tableName);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                return Task.FromResult((false, (string?)$"Directory does not exist: {dir}"));

            // Try a write test
            var testPath = tableName + ".reef_test";
            File.WriteAllText(testPath, "test");
            File.Delete(testPath);
            return Task.FromResult((true, (string?)$"Path is writable: {tableName}"));
        }
        catch (Exception ex)
        {
            return Task.FromResult((false, (string?)$"Cannot write to path: {ex.Message}"));
        }
    }

    // Private helpers

    private static async Task WriteCsvAsync(string path, IReadOnlyList<Dictionary<string, object?>> rows, bool append, CsvStyle style, CancellationToken ct)
    {
        var writer = new CsvWriter(style);
        var columns = rows.SelectMany(r => r.Keys).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var existing = append ? Header(path, style) : null;
        if (existing is not null)
        {
            var byHeader = columns.ToDictionary(writer.Guard, c => c, StringComparer.OrdinalIgnoreCase);
            if (byHeader.Keys.Except(existing, StringComparer.OrdinalIgnoreCase).FirstOrDefault() is { } extra)
                throw new InvalidOperationException($"{Path.GetFileName(path)} has no column {byHeader[extra]}. Write to a new file or remove the column");
            columns = [.. existing.Select(h => byHeader.GetValueOrDefault(h, h))];
        }
        // Rows can spell a column in another case
        var cells = rows.Select(r => new Dictionary<string, object?>(r, StringComparer.OrdinalIgnoreCase));
        await SaveAsync(path, append, stream => writer.WriteAsync(stream, columns, cells, existing is null, ct), ct);
    }

    private static List<string>? Header(string path, CsvStyle style)
    {
        if (!File.Exists(path))
            return null;
        using var reader = new StreamReader(path, TextEncodings.Get(style.Encoding));
        return new CsvRecordReader(reader, style.Delimiter[0], '"', trim: false, line: 0).Read();
    }

    private static async Task WriteJsonAsync(string path, IReadOnlyList<Dictionary<string, object?>> rows, bool append, CancellationToken ct)
    {
        List<Dictionary<string, object?>> all = [];
        if (append && File.Exists(path) && new FileInfo(path).Length > 0)
        {
            await using var existing = File.OpenRead(path);
            try
            {
                all = await JsonSerializer.DeserializeAsync<List<Dictionary<string, object?>>>(existing, cancellationToken: ct) ?? [];
            }
            catch (JsonException ex)
            {
                throw new InvalidOperationException($"{Path.GetFileName(path)} is not a JSON list, so Reef cannot add rows to it", ex);
            }
        }
        all.AddRange(rows);
        await SaveAsync(path, append: false, stream => JsonSerializer.SerializeAsync(stream, all, Indented, ct), ct);
    }

    private static Task WriteJsonLinesAsync(string path, IReadOnlyList<Dictionary<string, object?>> rows, bool append, CancellationToken ct) =>
        SaveAsync(path, append, async stream =>
        {
            await using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true);
            foreach (var row in rows)
            {
                ct.ThrowIfCancellationRequested();
                await writer.WriteLineAsync(JsonSerializer.Serialize(row));
            }
        }, ct);

    // A failed write leaves the target as it was
    private static async Task SaveAsync(string path, bool append, Func<Stream, Task> write, CancellationToken ct)
    {
        var staged = Path.GetTempFileName();
        try
        {
            await using (var stream = File.Create(staged))
                await write(stream);
            if (!append || !File.Exists(path))
            {
                await FileReplacer.ReplaceAsync(staged, path, 3, TimeSpan.FromSeconds(1));
                return;
            }
            await using var source = File.OpenRead(staged);
            await using var target = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
            if (target.Length > 0)
            {
                target.Seek(-1, SeekOrigin.End);
                // The last line of the file has no line end
                if (target.ReadByte() is not '\n')
                    target.Write("\n"u8);
            }
            await source.CopyToAsync(target, ct);
        }
        finally
        {
            File.Delete(staged);
        }
    }

    /// <summary>
    /// Resolves the output format. When the configured format is the default CSV,; infers JSON or JSONL from the file extension so users don't have to set both.; an explicitly configured non-CSV format always wins.
    /// </summary>
    private static string ResolveFormat(string? configuredFormat, string? filePath)
    {
        var fmt = (configuredFormat ?? "CSV").ToUpperInvariant();
        if (fmt != "CSV") return fmt;

        return Path.GetExtension(filePath ?? "").ToLowerInvariant() switch
        {
            ".json" => "JSON",
            ".jsonl" => "JSONL",
            _ => "CSV"
        };
    }
}
