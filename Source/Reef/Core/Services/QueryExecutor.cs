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

                if (result.Success)
                {
                    if (attempt > 0)
                    {
                        Log.Information("Query succeeded on attempt {Attempt} for connection {ConnectionName}",
                            attempt + 1, connection.Name);
                    }
                    return result;
                }

                // Non-success but no exception - return immediately
                return result;
            }
            catch (Microsoft.Data.SqlClient.SqlException ex) when (IsTransientSqlError(ex))
            {
                exceptions.Add(ex);
                Log.Warning("Transient SQL error on attempt {Attempt} for connection {ConnectionName}: {ErrorMessage}",
                    attempt + 1, connection.Name, ex.Message);

                if (attempt < maxRetries)
                {
                    var delaySeconds = 2 * (attempt + 1); // 2s, 4s, 6s
                    Log.Information("Retrying query in {DelaySeconds}s (attempt {Attempt}/{MaxRetries})",
                        delaySeconds, attempt + 1, maxRetries);
                    await Task.Delay(TimeSpan.FromSeconds(delaySeconds), ct);
                    attempt++;
                    continue;
                }
            }
            catch (MySqlConnector.MySqlException ex) when (IsTransientMySqlError(ex))
            {
                exceptions.Add(ex);
                Log.Warning("Transient MySQL error on attempt {Attempt} for connection {ConnectionName}: {ErrorMessage}",
                    attempt + 1, connection.Name, ex.Message);

                if (attempt < maxRetries)
                {
                    var delaySeconds = 2 * (attempt + 1);
                    await Task.Delay(TimeSpan.FromSeconds(delaySeconds), ct);
                    attempt++;
                    continue;
                }
            }
            catch (Npgsql.NpgsqlException ex) when (IsTransientPostgreSqlError(ex))
            {
                exceptions.Add(ex);
                Log.Warning("Transient PostgreSQL error on attempt {Attempt} for connection {ConnectionName}: {ErrorMessage}",
                    attempt + 1, connection.Name, ex.Message);

                if (attempt < maxRetries)
                {
                    var delaySeconds = 2 * (attempt + 1);
                    await Task.Delay(TimeSpan.FromSeconds(delaySeconds), ct);
                    attempt++;
                    continue;
                }
            }
            catch (Exception ex)
            {
                // Non-transient errors fail immediately
                totalStopwatch.Stop();
                Log.Error("Non-recoverable query execution error on connection {ConnectionName}: {ErrorMessage}", connection.Name, ex.Message);
                return (false, new List<Dictionary<string, object>>(), ex.Message, totalStopwatch.ElapsedMilliseconds);
            }

            attempt++;
        }

        // All retries exhausted
        totalStopwatch.Stop();
        var aggregateError = $"Query failed after {maxRetries + 1} attempts. Errors: {string.Join("; ", exceptions.Select(e => e.Message))}";
        Log.Error("Query execution failed after all retries: {Error}", aggregateError);
        return (false, new List<Dictionary<string, object>>(), aggregateError, totalStopwatch.ElapsedMilliseconds);
    }

    /// <summary>
    /// Core query execution logic (single attempt, no retry)
    /// </summary>
    private async Task<(bool Success, List<Dictionary<string, object>> Rows, string? ErrorMessage, long ExecutionTimeMs)>
        ExecuteQueryCoreAsync(Connection connection, string query, Dictionary<string, string>? parameters, int commandTimeout, CancellationToken ct)
    {
        var stopwatch = Stopwatch.StartNew();

        try
        {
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
            Log.Debug("Query: {Query}", query);

            await using var db = await databases.CreateAsync(connection.Type, connection.ConnectionString, ct, commandTimeout);
            if (db.State != ConnectionState.Open) await db.OpenAsync(ct);
            var rows = await ExecuteQueryWithDapper(db, query, parameters, commandTimeout, ct);

            stopwatch.Stop();
            Log.Debug("Query executed successfully. Rows returned: {RowCount}, Time: {ExecutionTimeMs}ms",
                rows.Count, stopwatch.ElapsedMilliseconds);

            return (true, rows, null, stopwatch.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            Log.Error("Error executing query on connection {ConnectionName}: {Error}", connection.Name, ex.Message);
            throw; // Re-throw for retry logic to handle
        }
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
    /// Execute a non-query command (UPDATE, INSERT, DELETE, stored procedure) against a database connection
    /// Returns number of rows affected instead of result rows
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

            Log.Information("Executing command on {ConnectionType} connection {ConnectionName}", connection.Type, connection.Name);
            Log.Debug("Command: {Command}", command);

            if (RecordConnection.Supports(connection.Type))
                return (false, 0, $"Use a Write step to insert {connection.Type} records.", stopwatch.ElapsedMilliseconds);

            await using var db = await databases.CreateAsync(connection.Type, connection.ConnectionString, CancellationToken.None);
            await db.OpenAsync();
            var rowsAffected = await db.ExecuteAsync(command, Bind(parameters), commandTimeout: commandTimeout);

            stopwatch.Stop();
            Log.Information("Command executed successfully. Rows affected: {RowsAffected}, Time: {ExecutionTimeMs}ms",
                rowsAffected, stopwatch.ElapsedMilliseconds);

            return (true, rowsAffected, null, stopwatch.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            Log.Error("Error executing command on connection {ConnectionName}: {Error}", connection.Name, ex.Message);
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
