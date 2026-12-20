using Reef.Legacy.Import.Exceptions;
using Reef.Legacy.Import.Models;

namespace Reef.Legacy.Import;

internal static class MigrationCli
{
    private const string Usage = "Usage: Reef migrate --from Reef.db --to Reef.new.db --dry-run [--keys .core]";

    public static async Task<int> RunAsync(string[] args)
    {
        using var cancellation = new CancellationTokenSource();
        void Cancel(object? sender, ConsoleCancelEventArgs e)
        {
            e.Cancel = true;
            cancellation.Cancel();
        }

        Console.CancelKeyPress += Cancel;
        try
        {
            return await RunAsync(args, Console.Out, Console.Error, cancellation.Token);
        }
        finally
        {
            Console.CancelKeyPress -= Cancel;
        }
    }

    internal static async Task<int> RunAsync(string[] args, TextWriter output, TextWriter error, CancellationToken ct)
    {
        if (args is ["--help"])
        {
            await output.WriteLineAsync(Usage);
            return 0;
        }

        try
        {
            var request = Parse(args);
            var inventory = await ImportPreflight.CheckAsync(request, ct);
            foreach (var (table, count) in inventory.Rows)
                await output.WriteLineAsync($"{table} {count}");
            await output.WriteLineAsync($"Provisional IDs assigned {inventory.AssignedIds}");
            await output.WriteLineAsync($"Encrypted values verified {inventory.Credentials}");
            await output.WriteLineAsync($"Workflow previews validated {inventory.Workflows}");
            await output.WriteLineAsync("Dry run passed. No target was created. Publication is unavailable.");
            return 0;
        }
        catch (ImportCheckException ex)
        {
            await error.WriteLineAsync(ex.Message);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            await error.WriteLineAsync("Dry run cancelled.");
        }
        catch (Exception)
        {
            await error.WriteLineAsync("Dry run failed. Check source integrity, file access and available disk space.");
        }
        return 1;
    }

    private static ImportRequest Parse(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        var dryRun = false;
        for (var i = 0; i < args.Length; i++)
        {
            var key = args[i];
            if (key == "--dry-run" && !dryRun)
            {
                dryRun = true;
                continue;
            }

            if (key is not ("--from" or "--to" or "--keys") || ++i == args.Length ||
                string.IsNullOrWhiteSpace(args[i]) || args[i].StartsWith("--", StringComparison.Ordinal) || !options.TryAdd(key, args[i]))
                throw new ImportCheckException(Usage);
        }

        if (!dryRun)
            throw new ImportCheckException("Database publication is unavailable. Use --dry-run for offline checks.");
        if (!options.TryGetValue("--from", out var from) || !options.TryGetValue("--to", out var to))
            throw new ImportCheckException(Usage);

        var source = Path.GetFullPath(from);
        var keys = options.GetValueOrDefault("--keys") ?? Path.Combine(Path.GetDirectoryName(source)!, ".core");
        return new(source, Path.GetFullPath(to), Path.GetFullPath(keys));
    }
}
