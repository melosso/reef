using Dapper;
using Microsoft.Data.Sqlite;
using Reef.Helpers;

namespace Reef.Core.Database;

internal static class DatabaseStartup
{
    private static readonly string[] BaseTables =
    [
        "ApiKeys", "ApplicationStartup", "AuditLog", "Connections", "DeltaSyncState", "DestinationEndpoints",
        "Destinations", "JobDependencies", "JobExecutions", "Jobs", "NotificationEmailTemplate",
        "NotificationSettings", "OidcSettings", "PendingEmailApprovals", "QueryTemplates", "UsernameHistory",
        "Users", "WebhookTriggers"
    ];

    private static readonly string[] WorkflowTables = [.. BaseTables, "Workflows", "WorkflowExecutions", "NodeRuns", "WorkflowHolds"];

    private static readonly string[] SecretTables = [.. WorkflowTables, "Secrets"];

    private static readonly string[] CurrentTables = [.. SecretTables, "TriggerDeliveries"];

    public static async Task EnsureSupportedAsync(string connectionString)
    {
        var options = new SqliteConnectionStringBuilder(connectionString);
        if (options.Mode == SqliteOpenMode.Memory || options.DataSource == ":memory:")
            return;

        var canCreate = options.Mode == SqliteOpenMode.ReadWriteCreate;
        options.Mode = SqliteOpenMode.ReadOnly;
        options.Cache = SqliteCacheMode.Private;
        options.Pooling = false;
        await using var db = new SqliteConnection(options.ToString());
        try
        {
            await db.OpenAsync();
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == SQLitePCL.raw.SQLITE_CANTOPEN && canCreate
            && !options.DataSource.StartsWith("file:", StringComparison.OrdinalIgnoreCase) && !File.Exists(options.DataSource))
        {
            return;
        }

        if (await db.ExecuteScalarAsync<int>("PRAGMA application_id") is not (0 or DevelopmentDemo.ApplicationId)
            || await db.ExecuteScalarAsync<int>("PRAGMA user_version") != 0
            || !await HasSupportedSchemaAsync(db))
            throw new InvalidOperationException(
                "Unsupported Reef database. Startup cannot convert legacy profiles or repair a mixed or unknown schema. " +
                "Keep the original database and .core keys with the matching Reef version. " +
                "Use a separate empty database for a new installation.");
    }

    private static async Task<bool> HasSupportedSchemaAsync(SqliteConnection db)
    {
        var tables = (await db.QueryAsync<string>("""
            SELECT name FROM sqlite_schema WHERE type IN ('table', 'view') AND name NOT GLOB 'sqlite_*'
            """)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (tables.Count == 0)
            return true;

        // Startup adds the missing tables
        var workflows = tables.SetEquals(CurrentTables) || tables.SetEquals(SecretTables) || tables.SetEquals(WorkflowTables);
        if (!workflows && !tables.SetEquals(BaseTables))
            return false;

        var columns = (await db.QueryAsync<string>("""
            SELECT s.name || '.' || c.name FROM sqlite_schema s JOIN pragma_table_info(s.name) c
            WHERE s.type = 'table' AND s.name NOT GLOB 'sqlite_*'
            """)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!tables.All(table => columns.Contains($"{table}.Id")) ||
            !columns.IsSupersetOf(["Users.PasswordHash", "Connections.ConnectionString", "Jobs.ScheduleType", "DeltaSyncState.RowHash"]))
            return false;

        // A reset creates the base tables before the next server start
        if (!workflows)
            return !columns.Contains("Users.Ulid") && !columns.Contains("DeltaSyncState.Scope");

        return columns.IsSupersetOf(["Workflows.DocumentJson", "Workflows.Version", "WorkflowExecutions.WorkflowId",
            "NodeRuns.WorkflowExecutionId", "WorkflowHolds.WorkflowExecutionId", "DeltaSyncState.Scope", "PendingEmailApprovals.WorkflowExecutionId"]);
    }
}
