using Dapper;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Reef.Core.Services;
using Reef.Helpers;
using Reef.Tests.Api;

namespace Reef.Tests.Helpers;

[Collection(ApiCollection.Name)]
public sealed class DevelopmentDemoTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
    private readonly ConfigurationManager _config = new()
    {
        ["REEF_DEMO_DIRECTORY"] = "demo",
        ["Reef:DatabasePath"] = "Reef.db"
    };

    [Fact]
    public void DevelopmentUsesTheSeededDatabaseAndItsOwnKeysAndExports()
    {
        var folder = CreateDatabase(DevelopmentDemo.ApplicationId);
        var secret = new EncryptionService(folder, exactRoot: true).Encrypt("demo connection");

        var selected = DevelopmentDemo.Configure(_config, true, _root.FullName);

        selected.Should().Be(folder);
        new EncryptionService(selected!).Decrypt(secret).Should().Be("demo connection");
        var database = Path.Combine(folder, "Reef.db");
        _config["Reef:DatabasePath"].Should().Be(database);
        new SqliteConnectionStringBuilder(_config.GetConnectionString("Reef")).DataSource.Should().Be(database);
        _config["Reef:ExportsPath"].Should().Be(Path.Combine(folder, "exports"));
        _config.GetValue<bool>("Reef:LocalhostOnly").Should().BeTrue();
    }

    [Theory]
    [InlineData(false, null, null)]
    [InlineData(true, "Reef:DatabasePath", "custom.db")]
    [InlineData(true, "REEF_DATABASE_PATH", "Reef.db")]
    [InlineData(true, "DATABASE_PATH", "other.db")]
    [InlineData(true, "ConnectionStrings:Reef", "Data Source=private.db")]
    public void LeavesProductionAndExplicitDatabasesAlone(bool development, string? key, string? value)
    {
        CreateDatabase(DevelopmentDemo.ApplicationId);
        if (key is not null)
            _config[key] = value;
        var before = _config.AsEnumerable().ToArray();

        DevelopmentDemo.Configure(_config, development, _root.FullName).Should().BeNull();

        _config.AsEnumerable().Should().BeEquivalentTo(before);
    }

    [Fact]
    public void IgnoresMissingAndUnmarkedDatabases()
    {
        DevelopmentDemo.Configure(_config, true, _root.FullName).Should().BeNull();
        _root.GetFileSystemInfos().Should().BeEmpty();

        CreateDatabase(123);

        DevelopmentDemo.Configure(_config, true, _root.FullName).Should().BeNull();
        _config.GetConnectionString("Reef").Should().BeNull();
    }

    [Fact]
    public void MissingDemoKeysRequireReseeding()
    {
        CreateDatabase(DevelopmentDemo.ApplicationId);

        var start = () => DevelopmentDemo.Configure(_config, true, _root.FullName);

        start.Should().Throw<InvalidOperationException>().WithMessage("*SeedWorkflows.cs*");
    }

    private string CreateDatabase(int applicationId)
    {
        var folder = _root.CreateSubdirectory("demo").FullName;
        using var db = new SqliteConnection($"Data Source={Path.Combine(folder, "Reef.db")};Pooling=False");
        db.Execute($"PRAGMA application_id = {applicationId}");
        return folder;
    }

    public void Dispose() => _root.Delete(true);
}
