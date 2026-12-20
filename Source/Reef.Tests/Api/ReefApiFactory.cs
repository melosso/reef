using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Reef.Core.Database.Records;

namespace Reef.Tests.Api;

// Boots Reef with a temporary data folder and the short environment variable names.
public class ReefApiFactory : WebApplicationFactory<Reef.Program>
{
    public string DataFolder { get; } = Directory.CreateTempSubdirectory("reef-api").FullName;

    public ReefApiFactory()
    {
        Environment.SetEnvironmentVariable("DATABASE_PATH", Path.Combine(DataFolder, "Reef.db"));
        Environment.SetEnvironmentVariable("ENCRYPTION_KEY", "ReefApiTestsEncryptionKey0123456789");
        // a log of its own so a parallel test run cannot hold the file
        Environment.SetEnvironmentVariable("Serilog__WriteTo__0__Args__path", Path.Combine(DataFolder, "log", "reef-.log"));
    }

    public RecordApiHandler Records { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.ConfigureServices(services => services.AddHttpClient(nameof(RecordDatabase))
            .ConfigurePrimaryHttpMessageHandler(() => Records).SetHandlerLifetime(Timeout.InfiniteTimeSpan));

    public const string AdminPassword = "Admin-Pass-123";

    private Task<(string Username, bool ChangeRequired)>? _admin;

    // The seeded admin account, signed in once with the one-time password from the log.
    public Task<(string Username, bool ChangeRequired)> SeededAdminAsync() => _admin ??= SignInSeededAdminAsync();

    private async Task<(string, bool)> SignInSeededAdminAsync()
    {
        CreateClient();
        var log = Directory.GetFiles(Path.Combine(DataFolder, "log"), "reef-*.log")
            .Select(f => { using var r = new StreamReader(new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)); return r.ReadToEnd(); });
        string seededName;
        using (var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Path.Combine(DataFolder, "Reef.db")};Pooling=False"))
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT Username FROM Users ORDER BY Id LIMIT 1";
            seededName = (string)cmd.ExecuteScalar()!;
        }
        // Other test databases seeded in this process log their admins here too.
        var seeded = Regex.Matches(string.Concat(log), @"Created the first admin account (\S+) with one-time password (\S+)").Last(m => m.Groups[1].Value == seededName);
        var (username, password) = (seeded.Groups[1].Value, seeded.Groups[2].Value);

        var client = await SignInAsync(username, password);
        var check = await client.PostAsJsonAsync("/api/auth/validate", new { token = client.DefaultRequestHeaders.Authorization!.Parameter });
        var changeRequired = (await check.Content.ReadFromJsonAsync<JsonObject>())!["passwordChangeRequired"]!.GetValue<bool>();
        (await client.PostAsJsonAsync("/api/auth/change-password", new { currentPassword = password, newPassword = AdminPassword })).EnsureSuccessStatusCode();
        return (username, changeRequired);
    }

    public async Task<HttpClient> CreateAdminClientAsync() => await SignInAsync((await SeededAdminAsync()).Username, AdminPassword);

    private async Task<HttpClient> SignInAsync(string username, string password)
    {
        var client = CreateClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { username, password });
        login.EnsureSuccessStatusCode();
        var token = (await login.Content.ReadFromJsonAsync<JsonObject>())!["token"]!.GetValue<string>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
            Directory.Delete(DataFolder, recursive: true);
    }
}
