using Reef.Legacy.Import.Exceptions;
using Reef.Legacy.Import.Models;

namespace Reef.Legacy.Import;

internal static class MigrationCli
{
    private const string Usage = "Usage: Reef migrate --from Reef.db --to Reef.new.db [--keys .core] [--dry-run]";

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
            using var snapshot = new SourceSnapshot();
            var connectionString = await snapshot.CopyAsync(request, ct);
            var inventory = await ImportPreflight.CheckAsync(connectionString, request.KeyDirectory, ct);
            foreach (var (table, count) in inventory.Rows)
                await output.WriteLineAsync($"{table} {count}");
            await output.WriteLineAsync($"Provisional IDs assigned {inventory.AssignedIds}");
            await output.WriteLineAsync($"Encrypted values verified {inventory.Credentials}");
            await output.WriteLineAsync($"Workflow previews validated {inventory.Workflows}");
            if (request.DryRun)
            {
                await output.WriteLineAsync("Dry run passed. No target was created.");
                return 0;
            }

            var synced = await new ImportPublisher(snapshot.Folder, request).PublishAsync(connectionString, ct);
            await output.WriteLineAsync($"Smart Sync rows kept {synced}");
            await output.WriteLineAsync("Target created. All workflows are inactive. Check Smart Sync in each workflow before you activate it.");
            return 0;
        }
        catch (ImportCheckException ex)
        {
            await error.WriteLineAsync(ex.Message);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            await error.WriteLineAsync("Migration cancelled.");
        }
        catch (Exception)
        {
            await error.WriteLineAsync("Migration failed. No target was created. Check source integrity, file access and available disk space.");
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

        if (!options.TryGetValue("--from", out var from) || !options.TryGetValue("--to", out var to))
            throw new ImportCheckException(Usage);

        var source = Path.GetFullPath(from);
        var keys = options.GetValueOrDefault("--keys") ?? Path.Combine(Path.GetDirectoryName(source)!, ".core");
        return new(source, Path.GetFullPath(to), Path.GetFullPath(keys), dryRun);
    }
}
