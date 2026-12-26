using System.Globalization;
using System.Text.RegularExpressions;
using Dapper;
using Microsoft.Data.Sqlite;
using Serilog;

namespace Reef.Core.Services;

public sealed partial class DatabaseMaintenance(DatabaseConfig config)
{
    private const int BackupsToKeep = 7;
    private const long MinFreeBytes = 100 * 1024 * 1024;
    private const string Partial = ".partial";
    private readonly SemaphoreSlim _gate = new(1);
    private readonly string _database = Path.GetFullPath(new SqliteConnectionStringBuilder(config.ConnectionString).DataSource);

    public async Task<string> BackupAsync()
    {
        await _gate.WaitAsync();
        try
        {
            var folder = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(_database)!, "backups"));
            // Left by a stopped process
            foreach (var file in folder.EnumerateFiles().Where(f => f.Name.EndsWith(Partial, StringComparison.Ordinal) && BackupName().IsMatch(f.Name[..^Partial.Length])).ToList())
                file.Delete();
            var path = Path.Combine(folder.FullName, $"reef_backup_{DateTime.UtcNow.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture)}.db");
            var partial = path + Partial;
            try
            {
                // VACUUM INTO writes a consistent copy while other connections write
                await using (var db = new SqliteConnection(config.ConnectionString))
                    await db.ExecuteAsync("VACUUM INTO @partial", new { partial });
                File.Move(partial, path, overwrite: true);
            }
            catch
            {
                File.Delete(partial);
                throw;
            }
            Rotate(folder, Path.GetFileName(path));
            return path;
        }
        finally
        {
            _gate.Release();
        }
    }

    // Returns the freed bytes
    public async Task<long> CompactAsync()
    {
        await _gate.WaitAsync();
        try
        {
            await using var db = new SqliteConnection(config.ConnectionString);
            await db.OpenAsync();
            var pageSize = await db.ExecuteScalarAsync<long>("PRAGMA page_size");
            var size = await db.ExecuteScalarAsync<long>("PRAGMA page_count") * pageSize;
            var free = await db.ExecuteScalarAsync<long>("PRAGMA freelist_count") * pageSize;
            if (free < MinFreeBytes || free * 4 < size)
                return 0;
            if (await db.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM WorkflowExecutions WHERE Status = 'Running')"))
            {
                Log.Information("Database was not compacted because a workflow is running");
                return 0;
            }
            // SQLite writes the data to a temporary file and to the log
            var needed = (size - free) * 2;
            var available = new DriveInfo(Path.GetDirectoryName(_database)!).AvailableFreeSpace;
            if (available < needed)
            {
                Log.Warning("Database was not compacted. It needs {Needed} MB of free disk space and has {Available} MB", needed / 1024 / 1024, available / 1024 / 1024);
                return 0;
            }
            // The file shrinks at the checkpoint
            await db.ExecuteAsync("VACUUM");
            await db.ExecuteAsync("PRAGMA wal_checkpoint(TRUNCATE)");
            var freed = size - await db.ExecuteScalarAsync<long>("PRAGMA page_count") * pageSize;
            Log.Information("Database compacted, {Freed} MB freed", freed / 1024 / 1024);
            return freed;
        }
        finally
        {
            _gate.Release();
        }
    }

    // The new backup stays, also after a clock change
    private static void Rotate(DirectoryInfo folder, string created)
    {
        foreach (var file in folder.EnumerateFiles().Where(f => f.Name != created && BackupName().IsMatch(f.Name)).OrderByDescending(f => f.Name, StringComparer.Ordinal).Skip(BackupsToKeep - 1).ToList())
        {
            try
            {
                file.Delete();
                Log.Information("Deleted old backup {File}", file.Name);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warning(ex, "Old backup {File} could not be deleted", file.Name);
            }
        }
    }

    [GeneratedRegex(@"\Areef_backup_[0-9]{8}_[0-9]{6}\.db\z")]
    private static partial Regex BackupName();
}
