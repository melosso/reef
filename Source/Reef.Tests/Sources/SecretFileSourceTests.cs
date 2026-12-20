using FluentAssertions;
using Reef.Core.Models;
using Reef.Core.Sources;

namespace Reef.Tests.Sources;

public sealed class SecretFileSourceTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("reef-source").FullName;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<IImportSource> Sources => [new LocalFileSource(), new NetworkShareImportSource()];

    public SecretFileSourceTests()
    {
        Directory.CreateDirectory(Path.Combine(_folder, ".core"));
        foreach (var name in new[] { "orders.csv", ".env", ".env.local", Path.Combine(".core", "jwt-secret") })
            File.WriteAllText(Path.Combine(_folder, name), "x");
    }

    [Theory]
    [MemberData(nameof(Sources))]
    public async Task NamedSecretFilesAreRefused(IImportSource source)
    {
        File.CreateSymbolicLink(Path.Combine(_folder, "link.txt"), Path.Combine(_folder, ".env"));
        foreach (var name in new[] { ".env", ".env.local", ".core/jwt-secret", "link.txt" })
            await FluentActions.Invoking(() => source.FetchAsync(Options(name, "Exact"), Ct))
                .Should().ThrowAsync<InvalidOperationException>().WithMessage("*holds secrets*");
    }

    [Theory]
    [MemberData(nameof(Sources))]
    public async Task PatternsSkipSecretFiles(IImportSource source)
    {
        var files = await source.FetchAsync(Options("orders.csv", "All"), Ct);
        files.Select(f => Path.GetFileName(f.Identifier)).Should().Equal("orders.csv");
    }

    private ImportSourceOptions Options(string name, string selection) =>
        new() { SourceFilePath = Path.Combine(_folder, name), SourceFileSelection = selection, SourceFilePattern = "*" };

    public void Dispose() => Directory.Delete(_folder, true);
}
