using Microsoft.Data.Sqlite;
using Reef.Legacy.Import.Exceptions;
using Reef.Legacy.Import.Models;

namespace Reef.Legacy.Import;

internal sealed class SourceSnapshot : IDisposable
{
    private static readonly string[] Suffixes = ["", "-wal", "-shm", "-journal"];
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("reef-preflight-");

    public string Folder => _folder.FullName;

    public async Task<string> CopyAsync(ImportRequest request, CancellationToken ct)
    {
        var source = new FileInfo(request.Source);
        if (!source.Exists || source.Length == 0 || source.LinkTarget is not null)
            throw new ImportCheckException("Use the original, nonempty database file as the source.");
        if (Path.Exists(request.Source + "-journal"))
            throw new ImportCheckException("Source has a rollback journal. Recover it with the original Reef version first.");

        var wal = new FileInfo(request.Source + "-wal");
        var size = source.Length + (wal.Exists ? wal.Length : 0);
        CheckTarget(request, size);

        var copy = Path.Combine(_folder.FullName, "snapshot.db");
        await CopyFileAsync(source, copy, ct);
        if (wal.Exists)
            await CopyFileAsync(wal, copy + "-wal", ct);
        if (Changed(source) || Changed(wal) || Path.Exists(request.Source + "-journal"))
            throw new ImportCheckException("Source changed during inspection. Stop all writers and retry.");

        return new SqliteConnectionStringBuilder
        {
            DataSource = copy,
            Mode = SqliteOpenMode.ReadOnly,
            Cache = SqliteCacheMode.Private,
            Pooling = false
        }.ToString();
    }

    private static void CheckTarget(ImportRequest request, long size)
    {
        var directory = Path.GetDirectoryName(request.Target);
        if (!Directory.Exists(directory))
            throw new ImportCheckException("The target directory must exist.");
        foreach (var suffix in Suffixes)
        {
            if (Path.Exists(request.Target + suffix) ||
                string.Equals(request.Target, request.Source + suffix, StringComparison.OrdinalIgnoreCase))
                throw new ImportCheckException("Choose a separate target with no existing database or sidecar files.");
        }

        var drive = DriveInfo.GetDrives().Where(d => directory.StartsWith(d.Name, StringComparison.OrdinalIgnoreCase))
            .MaxBy(d => d.Name.Length);
        if (drive is null || drive.AvailableFreeSpace < size)
            throw new ImportCheckException("The target volume needs at least the source database size in free space.");
    }

    private static bool Changed(FileInfo before)
    {
        var after = new FileInfo(before.FullName);
        return before.Exists != after.Exists ||
            before.Exists && (before.Length != after.Length || before.LastWriteTimeUtc != after.LastWriteTimeUtc);
    }

    private static async Task CopyFileAsync(FileInfo source, string destination, CancellationToken ct)
    {
        if (source.LinkTarget is not null)
            throw new ImportCheckException("Source sidecars must be regular files.");
        await using var input = source.Open(FileMode.Open, FileAccess.Read, FileShare.Read);
        await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await input.CopyToAsync(output, ct);
    }

    public void Dispose() => _folder.Delete(recursive: true);
}
