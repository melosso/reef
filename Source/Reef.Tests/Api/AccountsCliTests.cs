using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Reef.Helpers;
using Xunit;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class AccountsCliTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private Task<int> RunAsync(params string[] args) => RunAsync(Path.Combine(factory.DataFolder, "Reef.db"), args);

    private static Task<int> RunAsync(string databasePath, string[] args) =>
        AccountsCli.RunAsync(["accounts", .. args], new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Reef:DatabasePath"] = databasePath })
            .Build());

    private async Task<HttpStatusCode> LoginAsync(string username, string password) =>
        (await factory.CreateClient().PostAsJsonAsync("/api/auth/login", new { username, password }, _ct)).StatusCode;

    [Fact]
    public async Task CreatedAccountSignsInWithThePasswordSetFromTheShell()
    {
        factory.CreateClient();
        var name = $"cli{Guid.NewGuid():N}"[..16];

        (await RunAsync("create", name, "First-Pass-123", "user")).Should().Be(0);
        (await LoginAsync(name, "First-Pass-123")).Should().Be(HttpStatusCode.OK);

        (await RunAsync("password", name, "First-Pass-123")).Should().Be(1);
        (await RunAsync("password", name, "Second-Pass-123")).Should().Be(0);
        (await LoginAsync(name, "First-Pass-123")).Should().Be(HttpStatusCode.Unauthorized);
        (await LoginAsync(name, "Second-Pass-123")).Should().Be(HttpStatusCode.OK);

        (await RunAsync("disable", name)).Should().Be(0);
        (await LoginAsync(name, "Second-Pass-123")).Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task RejectsShortPasswordsUnknownAccountsAndRemovingTheLastAdmin()
    {
        var (admin, _) = await factory.SeededAdminAsync();

        (await RunAsync("create", "shortpass", "abc")).Should().Be(1);
        (await RunAsync("password", "nobody-here", "Secret-Pass-123")).Should().Be(1);
        (await RunAsync("demote", admin)).Should().Be(1);
        (await RunAsync("delete", admin)).Should().Be(1);
        (await RunAsync("unknown-command")).Should().Be(1);
    }

    [Fact]
    public async Task RenamedAccountSignsInWithItsNewName()
    {
        factory.CreateClient();
        var name = $"cli{Guid.NewGuid():N}"[..16];
        var renamed = $"{name}@reef.local";
        (await RunAsync("create", name, "Rename-Pass-123", "user")).Should().Be(0);

        (await RunAsync("rename", name, "bad name")).Should().Be(1);
        (await RunAsync("rename", name, renamed.ToUpperInvariant())).Should().Be(0);
        (await RunAsync("rename", renamed, renamed)).Should().Be(1);

        (await LoginAsync(renamed, "Rename-Pass-123")).Should().Be(HttpStatusCode.OK);
        (await LoginAsync(name, "Rename-Pass-123")).Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task RenameRefusesANameAnotherAccountHolds()
    {
        factory.CreateClient();
        var first = $"cli{Guid.NewGuid():N}"[..16];
        var second = $"cli{Guid.NewGuid():N}"[..16];
        (await RunAsync("create", first, "Rename-Pass-123", "user")).Should().Be(0);
        (await RunAsync("create", second, "Rename-Pass-123", "user")).Should().Be(0);

        (await RunAsync("rename", second, first)).Should().Be(1);
    }

    [Fact]
    public async Task NamesTheUnknownCommandAndTheUsageOfAMisusedOne()
    {
        factory.CreateClient();
        var error = new StringWriter();
        var original = Console.Error;
        Console.SetError(error);
        try
        {
            (await RunAsync("frobnicate", "a@reef.local")).Should().Be(1);
            (await RunAsync("promote")).Should().Be(1);
        }
        finally
        {
            Console.SetError(original);
        }

        error.ToString().Should().Contain("Unknown command \"frobnicate\"").And.Contain("accounts promote <username|email>");
    }

    [Fact]
    public async Task RefusesToCreateADatabaseThatDoesNotExist()
    {
        var path = Path.Combine(factory.DataFolder, "missing.db");

        (await RunAsync(path, ["list"])).Should().Be(1);
        File.Exists(path).Should().BeFalse();
    }
}
