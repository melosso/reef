using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Reef.Core.Models;
using Reef.Core.Services;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class LocalExportTests(ReefApiFactory factory)
{
    [Fact(DisplayName = "A save tries again when the folder is busy")]
    public async Task BusyFolder()
    {
        if (OperatingSystem.IsWindows())
            Assert.Skip("Windows has no file mode");
        using var files = new ExportFiles(factory, "old", "new");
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
        using var files = new ExportFiles(factory, "old", "new");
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

    [Fact(DisplayName = "A first save makes the folder and the file")]
    public async Task NewFile()
    {
        using var files = new ExportFiles(factory, "old", "new");

        var (success, path, error) = await files.SaveAsync("fresh/first.csv");

        success.Should().BeTrue(error);
        (await File.ReadAllTextAsync(path!, TestContext.Current.CancellationToken)).Should().Be("new");
    }

    [Fact(DisplayName = "A save through a link keeps the link")]
    public async Task Link()
    {
        if (OperatingSystem.IsWindows())
            Assert.Skip("Windows needs extra rights to make a link");
        using var files = new ExportFiles(factory, "old", "new");
        var link = File.CreateSymbolicLink(Path.Combine(files.Folder, "link.csv"), files.Target);

        (await files.SaveAsync("link.csv")).Success.Should().BeTrue();

        link.Refresh();
        link.LinkTarget.Should().Be(files.Target);
        (await File.ReadAllTextAsync(files.Target, TestContext.Current.CancellationToken)).Should().Be("new");
    }

    [Fact(DisplayName = "A reader never sees half a file")]
    public async Task HalfFile()
    {
        var size = 40_000_000;
        using var files = new ExportFiles(factory, new string('a', size), new string('b', size));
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
        using var files = new ExportFiles(factory, "old", "new");
        Directory.CreateDirectory(Path.Combine(files.Folder, "taken.csv"));

        var (success, _, error) = await files.SaveAsync("taken.csv");

        success.Should().BeFalse();
        error.Should().NotBeNullOrEmpty();
        Directory.GetFiles(files.Folder).Should().Equal(files.Target);
    }

    private sealed class ExportFiles : IDisposable
    {
        private readonly string _work = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"reef-local-{Guid.NewGuid():N}")).FullName;
        private readonly DestinationService _destinations;

        public ExportFiles(ReefApiFactory factory, string old, string made)
        {
            _destinations = factory.Services.CreateScope().ServiceProvider.GetRequiredService<DestinationService>();
            Directory.CreateDirectory(Folder);
            File.WriteAllText(Target, old);
            File.WriteAllText(Path.Combine(_work, "orders.csv"), made);
        }

        public string Folder { get; } = Path.Combine(AppContext.BaseDirectory, $"local-{Guid.NewGuid():N}");
        public string Target => Path.Combine(Folder, "orders.csv");

        public Task<(bool Success, string? FinalPath, string? ErrorMessage)> SaveAsync(string name = "orders.csv") => _destinations.SaveToDestinationAsync(
            Path.Combine(_work, "orders.csv"), DestinationType.Local, JsonSerializer.Serialize(new { CustomProperties = new { path = Path.Combine(Folder, name) } }));

        public void Dispose()
        {
            Directory.Delete(_work, true);
            Directory.Delete(Folder, true);
        }
    }
}
