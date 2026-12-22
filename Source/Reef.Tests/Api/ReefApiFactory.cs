using System.Net.Http.Headers;
using System.Text.Json.Nodes;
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
        // a log of its own so a parallel test run cannot hold the file
        Environment.SetEnvironmentVariable("Serilog__WriteTo__0__Args__path", Path.Combine(DataFolder, "log", "reef-.log"));
    }

    public RecordApiHandler Records { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.ConfigureServices(services => services.AddHttpClient(nameof(RecordDatabase))
            .ConfigurePrimaryHttpMessageHandler(() => Records).SetHandlerLifetime(Timeout.InfiniteTimeSpan));

    public const string AdminPassword = "Admin-Pass-123";

    private Task<(string Username, bool ChangeRequired)>? _admin;

    // The seeded admin account, signed in once with the one-time password from the bootstrap file.
    public Task<(string Username, bool ChangeRequired)> SeededAdminAsync() => _admin ??= SignInSeededAdminAsync();

    private async Task<(string, bool)> SignInSeededAdminAsync()
    {
        CreateClient();
        var path = Path.Combine(DataFolder, "Reef.db.bootstrap");
        var credentials = await File.ReadAllLinesAsync(path);
        var (username, password) = (credentials[0], credentials[1]);
        if (!OperatingSystem.IsWindows() && File.GetUnixFileMode(path) != (UnixFileMode.UserRead | UnixFileMode.UserWrite))
            throw new InvalidOperationException("Bootstrap file permissions must be private");
        foreach (var file in Directory.EnumerateFiles(Path.Combine(DataFolder, "log"), "reef-*.log"))
        {
            using var reader = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
            if ((await reader.ReadToEndAsync()).Contains(password, StringComparison.Ordinal))
                throw new InvalidOperationException("Bootstrap password reached the application log");
        }

        var client = await SignInAsync(username, password);
        var check = await client.PostAsJsonAsync("/api/auth/validate", new { token = client.DefaultRequestHeaders.Authorization!.Parameter });
        var changeRequired = (await check.Content.ReadFromJsonAsync<JsonObject>())!["passwordChangeRequired"]!.GetValue<bool>();
        (await client.PostAsJsonAsync("/api/auth/change-password", new { currentPassword = password, newPassword = AdminPassword })).EnsureSuccessStatusCode();
        if (File.Exists(path)) throw new InvalidOperationException("Bootstrap file survived password rotation");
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
