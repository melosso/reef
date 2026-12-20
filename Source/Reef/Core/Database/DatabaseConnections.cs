using System.Data.Common;
using System.Diagnostics;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using MySqlConnector;
using Npgsql;
using Reef.Core.Database.Records;
using Reef.Core.Services;

namespace Reef.Core.Database;

public sealed class DatabaseConnections(EncryptionService encryption, RecordDatabase records)
{
    public async Task<DbConnection> CreateAsync(string type, string value, CancellationToken ct, int timeout = 30)
    {
        if (RecordConnection.Supports(type))
            return await records.SnapshotAsync(type, value, timeout, ct);

        var cs = encryption.DecryptField(value) ?? "";
        return type.ToUpperInvariant() switch
        {
            "SQLSERVER" => new SqlConnection(new SqlConnectionStringBuilder(cs) { ApplicationName = "Reef" }.ConnectionString),
            "MYSQL" => new MySqlConnection(new MySqlConnectionStringBuilder(cs) { ApplicationName = "Reef" }.ConnectionString),
            "POSTGRES" or "POSTGRESQL" => new NpgsqlConnection(new NpgsqlConnectionStringBuilder(cs) { ApplicationName = "Reef" }.ConnectionString),
            "SQLITE" => new SqliteConnection(cs),
            _ => throw new NotSupportedException($"Unsupported database type: {type}")
        };
    }

    public async Task<(bool Success, string? Message, long ResponseTimeMs)> TestAsync(string type, string value, CancellationToken ct)
    {
        var timer = Stopwatch.StartNew();
        try
        {
            if (RecordConnection.Supports(type))
                await records.ProbeAsync(type, value, ct);
            else
            {
                await using var db = await CreateAsync(type, value, ct);
                await db.OpenAsync(ct);
                await db.ExecuteScalarAsync<int>(new CommandDefinition("SELECT 1", cancellationToken: ct));
            }
            return (true, "Connection successful", timer.ElapsedMilliseconds);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            return (false, ex.Message, timer.ElapsedMilliseconds);
        }
    }
}
