using System.Runtime.CompilerServices;
using FluentAssertions;
using Reef.Core.Models;
using Reef.Core.Secrets;
using Reef.Core.Services;

namespace Reef.Tests.Services;

public class QueryExecutorTests
{
    // plain connection strings skip decryption, and a real EncryptionService would pin the process wide key before the api tests set theirs
    private static QueryExecutor Executor()
    {
        var encryption = (EncryptionService)RuntimeHelpers.GetUninitializedObject(typeof(EncryptionService));
        var secrets = new ConnectionSecrets(new DatabaseConfig { ConnectionString = "" }, encryption);
        return new(new(secrets, new(Moq.Mock.Of<IHttpClientFactory>(), secrets)), new ValidationService());
    }

    private static readonly Connection Sqlite = new() { Name = "memory", Type = "SQLite", ConnectionString = "Data Source=:memory:", Hash = "" };

    [Fact]
    public async Task QueryBindsStringParameters()
    {
        var (success, rows, error, _) = await Executor().ExecuteQueryAsync(Sqlite, "SELECT @name AS Name", new() { ["@name"] = "O'Brien" }, ct: TestContext.Current.CancellationToken);

        success.Should().BeTrue(error);
        rows.Single()["Name"].Should().Be("O'Brien");
    }

    [Fact]
    public async Task CommandBindsStringParameters()
    {
        var (success, _, error, _) = await Executor().ExecuteCommandAsync(Sqlite, "SELECT @name", new() { ["@name"] = "O'Brien" }, ct: TestContext.Current.CancellationToken);

        success.Should().BeTrue(error);
    }
}
