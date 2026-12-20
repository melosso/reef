using Dapper;
using Microsoft.Data.Sqlite;
using Reef.Core.Services;

namespace Reef.Helpers;

public static class DevelopmentDemo
{
    public const int ApplicationId = 0x52454546;

    public static string? Configure(IConfiguration config, bool development, string launchDirectory)
    {
        var directory = EnvAliases.GetDirect("DEMO_DIRECTORY", key => config[key]);
        if (!development || directory is null)
            return null;

        var folder = Path.GetFullPath(directory, launchDirectory);
        var database = Path.Combine(folder, "Reef.db");
        var connection = config.GetConnectionString("Reef");
        var explicitPath = EnvAliases.GetDirect("DATABASE_PATH", key => config[key]);
        var configuredPath = connection is not null
            ? new SqliteConnectionStringBuilder(connection).DataSource
            : explicitPath ?? (config["Reef:DatabasePath"] is "Reef.db" ? null : config["Reef:DatabasePath"]);
        if (configuredPath is not null && configuredPath != database)
            return null;

        if (!File.Exists(database))
            return null;

        var options = new SqliteConnectionStringBuilder { DataSource = database, Mode = SqliteOpenMode.ReadOnly, Pooling = false };
        using var db = new SqliteConnection(options.ToString());
        db.Open();
        if (db.ExecuteScalar<int>("PRAGMA application_id") != ApplicationId)
            return null;
        if (!File.Exists(Path.Combine(folder, ".core", EncryptionService.PrivateKeyFileName)))
            throw new InvalidOperationException("Demo keys are missing. Run dotnet run .contrib/SeedWorkflows.cs again from the repository root.");

        options.Mode = SqliteOpenMode.ReadWrite;
        config["ConnectionStrings:Reef"] = connection ?? options.ToString();
        config["Reef:DatabasePath"] = database;
        config["Reef:ExportsPath"] = Path.Combine(folder, "exports");
        config["Reef:LocalhostOnly"] = "true";
        return folder;
    }
}
