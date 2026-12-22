using Dapper;
using Reef.Core.Database;
using Reef.Core.Database.Records;
using Reef.Core.Models;
using Serilog;
using System.Data;
using System.Diagnostics;

namespace Reef.Core.Services;

public class QueryExecutor(DatabaseConnections databases, ValidationService validation)
{
    private const int DefaultCommandTimeout = 30;

    /// <summary>
    /// Execute a SQL query against a database connection with retry logic for transient errors
    /// </summary>
    /// <param name="connection">Database connection configuration</param>
    /// <param name="query">SQL query to execute</param>
    /// <param name="parameters">Optional parameter values for substitution</param>
    /// <param name="commandTimeout">Query timeout in seconds (default: 30)</param>
    /// <param name="maxRetries">Maximum retry attempts for transient errors (default: 2)</param>
    /// <returns>Tuple containing success status, result rows, error message, and execution time</returns>
    public async Task<(bool Success, List<Dictionary<string, object>> Rows, string? ErrorMessage, long ExecutionTimeMs)>
        ExecuteQueryAsync(Connection connection, string query, Dictionary<string, string>? parameters = null, int commandTimeout = DefaultCommandTimeout, int maxRetries = 2, CancellationToken ct = default)
    {
        return await ExecuteQueryWithRetryAsync(connection, query, parameters, commandTimeout, maxRetries, ct);
    }

    /// <summary>
    /// Internal method with retry logic for transient database errors
    /// </summary>
    private async Task<(bool Success, List<Dictionary<string, object>> Rows, string? ErrorMessage, long ExecutionTimeMs)>
        ExecuteQueryWithRetryAsync(Connection connection, string query, Dictionary<string, string>? parameters, int commandTimeout, int maxRetries, CancellationToken ct)
    {
        int attempt = 0;
        List<Exception> exceptions = new();
        var totalStopwatch = Stopwatch.StartNew();

        while (attempt <= maxRetries)
        {
            try
            {
                var result = await ExecuteQueryCoreAsync(connection, query, parameters, commandTimeout, ct);

                if (result.Success && attempt > 0)
                    Log.Debug("Query succeeded on attempt {QueryAttempt} for connection {ConnectionName}", attempt + 1, connection.Name);
                return result;
            }
            catch (Exception ex) when (ex switch
            {
                Microsoft.Data.SqlClient.SqlException sql => IsTransientSqlError(sql),
                MySqlConnector.MySqlException mysql => IsTransientMySqlError(mysql),
                Npgsql.NpgsqlException postgres => IsTransientPostgreSqlError(postgres),
                _ => false
            })
            {
                exceptions.Add(ex);
                if (attempt < maxRetries)
                {
                    var delaySeconds = 2 * (attempt + 1);
                    ExecutionLogContext.Event("Query.Retry").Warning(
                        "{ConnectionType} query failed on attempt {QueryAttempt}, retrying in {DelaySeconds} s",
                        connection.Type, attempt + 1, delaySeconds);
                    await Task.Delay(TimeSpan.FromSeconds(delaySeconds), ct);
                }
            }
            catch (Exception ex)
            {
                // Non-transient errors fail immediately
                totalStopwatch.Stop();
                return (false, new List<Dictionary<string, object>>(), ex.Message, totalStopwatch.ElapsedMilliseconds);
            }

            attempt++;
        }

        // All retries exhausted
        totalStopwatch.Stop();
        var aggregateError = $"Query failed after {maxRetries + 1} attempts. Errors: {string.Join("; ", exceptions.Select(e => e.Message))}";
        return (false, new List<Dictionary<string, object>>(), aggregateError, totalStopwatch.ElapsedMilliseconds);
    }

    /// <summary>
    /// Core query execution logic (single attempt, no retry)
    /// </summary>
    private async Task<(bool Success, List<Dictionary<string, object>> Rows, string? ErrorMessage, long ExecutionTimeMs)>
        ExecuteQueryCoreAsync(Connection connection, string query, Dictionary<string, string>? parameters, int commandTimeout, CancellationToken ct)
    {
        var stopwatch = Stopwatch.StartNew();

        // Validate query before execution
        var validationResult = await validation.ValidateQueryAsync(query, connection.Type);
        if (!validationResult.IsValid)
        {
            Log.Warning("Query validation failed for connection {ConnectionName}: {ErrorMessage}", connection.Name, validationResult.ErrorMessage);
            return (false, new List<Dictionary<string, object>>(), validationResult.ErrorMessage, stopwatch.ElapsedMilliseconds);
        }

        // Log warnings if any
        foreach (var warning in validationResult.Warnings)
        {
            Log.Warning("Query validation warning for {ConnectionName}: {Warning}", connection.Name, warning);
        }

        Log.Debug("Executing query on {ConnectionType} connection {ConnectionName}", connection.Type, connection.Name);

        await using var db = await databases.CreateAsync(connection.Type, connection.ConnectionString, ct, commandTimeout);
        if (db.State != ConnectionState.Open) await db.OpenAsync(ct);
        var rows = await ExecuteQueryWithDapper(db, query, parameters, commandTimeout, ct);

        stopwatch.Stop();
        Log.Debug("Query executed successfully. Rows returned: {RowCount}, Time: {DurationMs}ms",
            rows.Count, stopwatch.ElapsedMilliseconds);

        return (true, rows, null, stopwatch.ElapsedMilliseconds);
    }

    /// <summary>
    /// Detect transient SQL Server errors that should be retried
    /// </summary>
    private bool IsTransientSqlError(Microsoft.Data.SqlClient.SqlException ex)
    {
        // SQL Server transient error codes
        // -2: Timeout
        // 1205: Deadlock victim
        // 1204: Lock issue
        // 40197, 40501, 40613: Azure SQL transient errors
        // 49918, 49919, 49920: Azure SQL resource errors
        var transientErrors = new[] { -2, 1205, 1204, 40197, 40501, 40613, 49918, 49919, 49920 };
        return transientErrors.Contains(ex.Number);
    }

    /// <summary>
    /// Detect transient MySQL errors that should be retried
    /// </summary>
    private bool IsTransientMySqlError(MySqlConnector.MySqlException ex)
    {
        // MySQL transient error codes
        // 1205: Lock wait timeout
        // 1213: Deadlock
        // 2006: Server has gone away
        // 2013: Lost connection during query
        var transientErrors = new[] { 1205, 1213, 2006, 2013 };
        return transientErrors.Contains(ex.Number);
    }

    /// <summary>
    /// Detect transient PostgreSQL errors that should be retried
    /// </summary>
    private bool IsTransientPostgreSqlError(Npgsql.NpgsqlException ex)
    {
        // PostgreSQL transient error codes (SQLSTATE)
        // 40001: Serialization failure
        // 40P01: Deadlock detected
        // 53300: Too many connections
        // 57P03: Cannot connect now
        var transientSqlStates = new[] { "40001", "40P01", "53300", "57P03" };
        return ex.SqlState != null && transientSqlStates.Contains(ex.SqlState);
    }

    /// <summary>
    /// Execute a non-query command (UPDATE, INSERT, DELETE, stored procedure) against a database connection; returns number of rows affected instead of result rows
    /// </summary>
    /// <param name="connection">Database connection configuration</param>
    /// <param name="command">SQL command to execute</param>
    /// <param name="parameters">Optional parameter values for substitution</param>
    /// <param name="commandTimeout">Command timeout in seconds (default: 30)</param>
    /// <returns>Tuple containing success status, rows affected, error message, and execution time</returns>
    public async Task<(bool Success, int RowsAffected, string? ErrorMessage, long ExecutionTimeMs)>
        ExecuteCommandAsync(Connection connection, string command, Dictionary<string, string>? parameters = null, int commandTimeout = DefaultCommandTimeout)
    {
        var stopwatch = Stopwatch.StartNew();

        try
        {
            // Validate command before execution
            var validationResult = await validation.ValidateCommandAsync(command, connection.Type);
            if (!validationResult.IsValid)
            {
                Log.Warning("Command validation failed for connection {ConnectionName}: {ErrorMessage}", connection.Name, validationResult.ErrorMessage);
                return (false, 0, validationResult.ErrorMessage, stopwatch.ElapsedMilliseconds);
            }

            foreach (var warning in validationResult.Warnings)
            {
                Log.Warning("Command validation warning for {ConnectionName}: {Warning}", connection.Name, warning);
            }

            Log.Debug("Executing command on {ConnectionType} connection {ConnectionName}", connection.Type, connection.Name);

            if (RecordConnection.Supports(connection.Type))
                return (false, 0, $"Use a Write step to insert {connection.Type} records.", stopwatch.ElapsedMilliseconds);

            await using var db = await databases.CreateAsync(connection.Type, connection.ConnectionString, CancellationToken.None);
            await db.OpenAsync();
            var rowsAffected = await db.ExecuteAsync(command, Bind(parameters), commandTimeout: commandTimeout);

            stopwatch.Stop();
            Log.Debug("Command executed successfully. Rows affected: {RowsAffected}, Time: {DurationMs}ms",
                rowsAffected, stopwatch.ElapsedMilliseconds);

            return (true, rowsAffected, null, stopwatch.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            return (false, 0, ex.Message, stopwatch.ElapsedMilliseconds);
        }
    }

    // Dapper reads a dictionary only as IEnumerable<KeyValuePair<string, object>>, any other dictionary is read as a property template
    private static DynamicParameters? Bind(Dictionary<string, string>? parameters) =>
        parameters is { Count: > 0 } ? new DynamicParameters(parameters.ToDictionary(p => p.Key, p => (object)p.Value)) : null;

    /// <summary>
    /// Execute query using Dapper with native parameterization and convert results to dictionary list
    /// </summary>
    private async Task<List<Dictionary<string, object>>> ExecuteQueryWithDapper(
        IDbConnection connection, string query, Dictionary<string, string>? parameters, int commandTimeout, CancellationToken ct)
    {
        var paramObject = Bind(parameters);

        var result = await connection.QueryAsync(new CommandDefinition(query, paramObject, commandTimeout: commandTimeout, cancellationToken: ct));

        var rows = new List<Dictionary<string, object>>();

        foreach (var row in result)
        {
            var dict = new Dictionary<string, object>();
            var dapperRow = row as IDictionary<string, object>;

            if (dapperRow != null)
            {
                foreach (var kvp in dapperRow)
                {
                    dict[kvp.Key] = kvp.Value == DBNull.Value ? null! : kvp.Value;
                }
            }

            rows.Add(dict);
        }

        return rows;
    }

    public Task<(bool Success, string? Message, long ResponseTimeMs)> TestConnectionAsync(Connection connection) =>
        databases.TestAsync(connection.Type, connection.ConnectionString, CancellationToken.None);
}
