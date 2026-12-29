using System.Text.Json;
using FluentAssertions;
using Reef.Core.Destinations;

namespace Reef.Tests.Destinations;

public class LocalDestinationTests
{
    [Fact]
    public async Task DestinationInTheTempFolderKeepsTheExportAndExplainsWhy()
    {
        var export = Path.Combine(Path.GetTempPath(), $"reef-local-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(export, "[]", TestContext.Current.CancellationToken);
        try
        {
            var (success, _, error) = await new LocalDestination().SaveAsync(export, JsonSerializer.Serialize(new { path = Path.GetTempPath() }));

            success.Should().BeFalse();
            error.Should().Contain("temporary folder");
            File.Exists(export).Should().BeTrue();
        }
        finally
        {
            File.Delete(export);
        }
    }

    [Fact(DisplayName = "A save tries again when the folder is busy")]
    public async Task BusyFolder()
    {
        if (OperatingSystem.IsWindows())
            Assert.Skip("Windows has no file mode");
        using var files = new ExportFiles("old", "new");
        Allow(UnixFileMode.UserRead | UnixFileMode.UserExecute);
        var release = Task.Run(async () =>
        {
            await Task.Delay(700, TestContext.Current.CancellationToken);
            Allow(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }, TestContext.Current.CancellationToken);

        var (success, _, error) = await files.SaveAsync();
        await release;

        success.Should().BeTrue(error);
        (await File.ReadAllTextAsync(files.Target, TestContext.Current.CancellationToken)).Should().Be("new");

        void Allow(UnixFileMode mode)
        {
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(files.Folder, mode);
        }
    }

    [Fact(DisplayName = "A locked file is replaced when the lock ends")]
    public async Task LockedFile()
    {
        using var files = new ExportFiles("old", "new");
        var holder = new FileStream(files.Target, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var release = Task.Run(async () =>
        {
            await Task.Delay(700, TestContext.Current.CancellationToken);
            await holder.DisposeAsync();
        }, TestContext.Current.CancellationToken);

        var (success, _, error) = await files.SaveAsync();
        await release;

        success.Should().BeTrue(error);
        (await File.ReadAllTextAsync(files.Target, TestContext.Current.CancellationToken)).Should().Be("new");
    }

    [Fact(DisplayName = "A reader never sees half a file")]
    public async Task HalfFile()
    {
        var size = 40_000_000;
        using var files = new ExportFiles(new string('a', size), new string('b', size));
        var sizes = new HashSet<long>();
        var save = files.SaveAsync();
        while (!save.IsCompleted)
            sizes.Add(new FileInfo(files.Target).Length);

        (await save).Success.Should().BeTrue();
        sizes.Should().BeSubsetOf([size]);
        Directory.GetFiles(files.Folder).Should().ContainSingle();
    }

    [Fact(DisplayName = "A failed save keeps the old file")]
    public async Task FailedSave()
    {
        using var files = new ExportFiles("old", "new");
        Directory.CreateDirectory(Path.Combine(files.Folder, "taken.csv"));

        var (success, _, error) = await files.SaveAsync("taken.csv");

        success.Should().BeFalse();
        error.Should().NotBeNullOrEmpty();
        Directory.GetFiles(files.Folder).Should().Equal(files.Target);
    }

    private sealed class ExportFiles : IDisposable
    {
        private readonly string _source = Path.Combine(Path.GetTempPath(), $"reef-local-{Guid.NewGuid():N}.csv");

        public ExportFiles(string old, string made)
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(Target, old);
            File.WriteAllText(_source, made);
        }

        public string Folder { get; } = Path.Combine(AppContext.BaseDirectory, $"local-{Guid.NewGuid():N}");
        public string Target => Path.Combine(Folder, "orders.csv");

        public Task<(bool Success, string? FinalPath, string? ErrorMessage)> SaveAsync(string name = "orders.csv") =>
            new LocalDestination().SaveAsync(_source, JsonSerializer.Serialize(new { path = Path.Combine(Folder, name) }));

        public void Dispose()
        {
            File.Delete(_source);
            Directory.Delete(Folder, true);
        }
    }
}
