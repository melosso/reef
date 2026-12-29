using Reef.Core.Database.Records;
using System.Data;
using System.Data.Common;
using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Data.SqlClient;
using MySqlConnector;
using Npgsql;
using Reef.Core.Models;
using Reef.Core.Services;
using Serilog;
using Reef.Legacy.Models;

namespace Reef.Core.Targets;

public class DatabaseImportTarget : IImportTarget
{
    private readonly EncryptionService _encryptionService;
    private readonly RecordDatabase _records;

    public DatabaseImportTarget(EncryptionService encryptionService, RecordDatabase records)
    {
        _encryptionService = encryptionService;
        _records = records;
    }

    // WriteBatchAsync (Insert / Upsert / Append) 

    public async Task<ImportBatchResult> WriteBatchAsync(
        IReadOnlyList<Dictionary<string, object?>> rows,
        ImportWriteContext context,
        CancellationToken ct = default)
    {
        if (context.TargetConnection is { } target && RecordConnection.Supports(target.Type))
            return await _records.InsertAsync(target, context, rows, ct);
        if (!rows.Any()) return new ImportBatchResult();

        using var db = OpenConnection(context.TargetConnection!);
        await db.OpenAsync(ct);

        return context.LoadStrategy switch
        {
            "Upsert" => await UpsertBatchAsync(db, rows, context, ct),
            "Append" or "Insert" => await InsertBatchAsync(db, rows, context, ct),
            _ => await InsertBatchAsync(db, rows, context, ct)
        };
    }

    // FullReplaceAsync 

    public async Task<ImportBatchResult> FullReplaceAsync(
        List<Dictionary<string, object?>> rows,
        ImportWriteContext context,
        CancellationToken ct = default)
    {
        using var db = OpenConnection(context.TargetConnection!);
        await db.OpenAsync(ct);

        var result = new ImportBatchResult();
        using var tx = await db.BeginTransactionAsync(ct);

        try
        {
            // Truncate target table
            var truncateSql = $"TRUNCATE TABLE {QuoteTable(context.TargetConnection!.Type, context.TargetTable)}";
            await db.ExecuteAsync(new CommandDefinition(truncateSql, transaction: tx,
                commandTimeout: context.CommandTimeoutSeconds, cancellationToken: ct));

            Log.Debug("FullReplace: truncated {Table}", context.TargetTable);

            // Insert all rows in batches
            var written = 0;
            foreach (var batch in rows.Chunk(context.BatchSize))
            {
                ct.ThrowIfCancellationRequested();
                var batchResult = await InsertBatchInternalAsync(db, tx, batch, context, ct);
                foreach (var error in batchResult.Errors)
                    error.RowNumber += written;
                written += batch.Length;
                result.RowsInserted += batchResult.RowsInserted;
                result.RowsSkipped += batchResult.RowsSkipped;
                result.RowsFailed += batchResult.RowsFailed;
                result.Errors.AddRange(batchResult.Errors);
            }

            await tx.CommitAsync(ct);
            Log.Information("FullReplace: inserted {Count} rows into {Table}", result.RowsInserted, context.TargetTable);
            return result;
        }
        catch
        {
            await tx.RollbackAsync(ct);
            throw;
        }
    }

    // ApplyDeletesAsync 

    public async Task<int> ApplyDeletesAsync(
        IReadOnlyList<string> deletedReefIds,
        string reefIdColumn,
        ImportProfile profile,
        ImportWriteContext context,
        CancellationToken ct = default)
    {
        if (!deletedReefIds.Any()) return 0;

        var connType = context.TargetConnection!.Type;
        var table = QuoteTable(connType, context.TargetTable);
        var idColumn = QuoteIdentifier(connType, reefIdColumn);

        string? sql = profile.DeltaSyncDeleteStrategy?.ToUpperInvariant() switch
        {
            "NONE" => null,
            "HARDDELETE" => $"DELETE FROM {table} WHERE {idColumn} IN @Ids",
            _ when !string.IsNullOrWhiteSpace(profile.DeltaSyncDeleteColumn) =>
                $"UPDATE {table} SET {QuoteIdentifier(connType, profile.DeltaSyncDeleteColumn)} = @DeleteValue WHERE {idColumn} IN @Ids",
            _ => null
        };
        if (sql is null) return 0;

        var deleteValue = profile.DeltaSyncDeleteValue ?? "1";
        object typedDeleteValue = long.TryParse(deleteValue, out var number) ? number
            : bool.TryParse(deleteValue, out var flag) ? flag
            : deleteValue;

        using var db = OpenConnection(context.TargetConnection);
        await db.OpenAsync(ct);

        int affected = 0;
        foreach (var batch in deletedReefIds.Chunk(500))
            affected += await db.ExecuteAsync(new CommandDefinition(sql, new { Ids = batch, DeleteValue = typedDeleteValue },
                commandTimeout: context.CommandTimeoutSeconds, cancellationToken: ct));

        Log.Information("ApplyDeletes: {Count} rows deleted/marked from {Table}", affected, profile.TargetTable);
        return affected;
    }

    // GetTableSchemaAsync 

    public async Task<List<TargetColumnInfo>> GetTableSchemaAsync(
        Connection connection,
        string tableName,
        CancellationToken ct = default)
    {
        if (RecordConnection.Supports(connection.Type))
        {
            var sample = await _records.ProbeAsync(connection.Type, connection.ConnectionString, ct, tableName);
            return sample?.Select(field => new TargetColumnInfo
            {
                ColumnName = field.Key,
                DataType = field.Value?.GetValueKind().ToString() ?? "Null",
                IsNullable = true
            }).ToList() ?? [];
        }

        using var db = OpenConnection(connection);
        await db.OpenAsync(ct);

        var (schema, table) = ParseTableName(tableName);

        var sql = connection.Type.ToUpperInvariant() switch
        {
            "SQLSERVER" or "MSSQL" => SqlServerSchemaQuery(schema, table),
            "MYSQL" or "MARIADB" => MySqlSchemaQuery(table),
            "POSTGRESQL" or "POSTGRES" => PostgresSchemaQuery(schema, table),
            "SQLITE" => SqliteSchemaQuery(table),
            _ => SqlServerSchemaQuery(schema, table)
        };

        try
        {
            var rows = await db.QueryAsync<dynamic>(new CommandDefinition(sql, commandTimeout: 30, cancellationToken: ct));
            return rows.Select(r => new TargetColumnInfo
            {
                ColumnName = (string)r.ColumnName,
                DataType = (string)r.DataType,
                IsNullable = ((string?)r.IsNullable)?.Equals("YES", StringComparison.OrdinalIgnoreCase) ?? true,
                IsPrimaryKey = IsTruthy((object?)r.IsPrimaryKey),
                MaxLength = r.MaxLength is DBNull ? null : (int?)r.MaxLength,
                Precision = r.Precision is DBNull ? null : (int?)r.Precision,
                Scale = r.Scale is DBNull ? null : (int?)r.Scale
            }).ToList();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "GetTableSchemaAsync: could not retrieve schema for {Table}", tableName);
            return new List<TargetColumnInfo>();
        }
    }

    // TestAsync

    public async Task<(bool Success, string? Message)> TestAsync(
        Connection connection,
        string tableName,
        CancellationToken ct = default)
    {
        try
        {
            if (RecordConnection.Supports(connection.Type))
            {
                await _records.ProbeAsync(connection.Type, connection.ConnectionString, ct, tableName);
                return (true, "Record API reachable.");
            }

            using var db = OpenConnection(connection);
            await db.OpenAsync(ct);

            // Check if table exists
            var (schema, table) = ParseTableName(tableName);
            var exists = await TableExistsAsync(db, connection.Type, schema, table, ct);
            return exists
                ? (true, $"Connected. Table '{tableName}' exists.")
                : (false, $"Connected but table '{tableName}' not found.");
        }
        catch (Exception ex)
        {
            return (false, $"Connection test failed: {ex.Message}");
        }
    }

    // Insert batch──

    private async Task<ImportBatchResult> InsertBatchAsync(
        DbConnection db,
        IReadOnlyList<Dictionary<string, object?>> rows,
        ImportWriteContext context,
        CancellationToken ct)
    {
        var result = new ImportBatchResult();

        foreach (var batch in rows.Chunk(context.BatchSize))
        {
            ct.ThrowIfCancellationRequested();
            using var tx = await db.BeginTransactionAsync(ct);
            try
            {
                var batchResult = await InsertBatchInternalAsync(db, tx, batch, context, ct);
                var undone = batchResult.RowsFailed > 0 && context.OnRowFailure == "Rollback";
                if (undone)
                    await tx.RollbackAsync(ct);
                else
                    await tx.CommitAsync(ct);

                result.RowsInserted += undone ? 0 : batchResult.RowsInserted;
                result.RowsUpdated += undone ? 0 : batchResult.RowsUpdated;
                result.RowsSkipped += batchResult.RowsSkipped;
                result.RowsFailed += batchResult.RowsFailed;
                result.Errors.AddRange(batchResult.Errors);
            }
            catch (Exception ex)
            {
                await tx.RollbackAsync(ct);
                if (context.OnRowFailure == "Fail")
                    throw;
                Log.Warning(ex, "Insert batch failed, skipping batch: {Message}", ex.Message);
                result.RowsFailed += batch.Length;
                result.Errors.Add(new ImportRowError
                {
                    RowNumber = -1,
                    ErrorMessage = ex.Message,
                    ErrorType = ClassifyException(ex)
                });
            }
        }

        return result;
    }

    private async Task<ImportBatchResult> InsertBatchInternalAsync(
        IDbConnection db,
        IDbTransaction tx,
        Dictionary<string, object?>[] rows,
        ImportWriteContext context,
        CancellationToken ct)
    {
        var result = new ImportBatchResult();
        var connType = context.TargetConnection!.Type.ToUpperInvariant();
        var table = context.TargetTable;

        int rowNum = 0;
        foreach (var row in rows)
        {
            ct.ThrowIfCancellationRequested();
            rowNum++;

            var mappedRow = row;
            if (!mappedRow.Any()) { result.RowsSkipped++; continue; }

            try
            {
                var cols = string.Join(", ", mappedRow.Keys.Select(c => QuoteIdentifier(connType, c)));
                var parms = string.Join(", ", mappedRow.Keys.Select(c => Param(mappedRow, c)));
                var sql = RowSql(connType, $"INSERT INTO {QuoteTable(connType, table)} ({cols}) VALUES ({parms})");

                var dynParams = Params(mappedRow);

                await db.ExecuteAsync(new CommandDefinition(sql, dynParams, tx,
                    commandTimeout: context.CommandTimeoutSeconds, cancellationToken: ct));

                result.RowsInserted++;
            }
            catch (Exception ex) when (IsConstraintViolation(ex))
            {
                await UndoRowAsync(db, tx, connType, ct);
                if (context.OnConstraintViolation == "SkipRow")
                {
                    result.RowsSkipped++;
                    Log.Debug("Insert: skipped constraint violation at row {RowNum}", rowNum);
                }
                else if (context.OnConstraintViolation == "Overwrite")
                {
                    // Fall through to update
                    try
                    {
                        var updated = await TryUpdateAsync(db, tx, table, connType, mappedRow, context, ct);
                        if (updated) result.RowsUpdated++;
                        else { result.RowsSkipped++; }
                    }
                    catch (Exception ue)
                    {
                        HandleRowError(result, rowNum, null, ue, context.OnRowFailure);
                    }
                }
                else
                {
                    HandleRowError(result, rowNum, null, ex, context.OnRowFailure);
                    if (context.OnRowFailure == "Fail") throw;
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                await UndoRowAsync(db, tx, connType, ct);
                HandleRowError(result, rowNum, null, ex, context.OnRowFailure);
                if (context.OnRowFailure == "Fail") throw;
            }
        }

        return result;
    }

    // One failed statement ends a Postgres transaction, so each row gets a savepoint in the same round trip
    private static string RowSql(string connType, string sql) => IsPostgres(connType) ? $"SAVEPOINT reef_row; {sql}; RELEASE SAVEPOINT reef_row" : sql;

    private static async Task UndoRowAsync(IDbConnection db, IDbTransaction tx, string connType, CancellationToken ct)
    {
        if (IsPostgres(connType))
            await db.ExecuteAsync(new CommandDefinition("ROLLBACK TO SAVEPOINT reef_row", transaction: tx, cancellationToken: ct));
    }

    private static bool IsPostgres(string connType) => connType is "POSTGRESQL" or "POSTGRES";

    // Upsert batch──

    private async Task<ImportBatchResult> UpsertBatchAsync(
        DbConnection db,
        IReadOnlyList<Dictionary<string, object?>> rows,
        ImportWriteContext context,
        CancellationToken ct)
    {
        var result = new ImportBatchResult();
        var connType = context.TargetConnection!.Type.ToUpperInvariant();

        int rowNum = 0;
        foreach (var batch in rows.Chunk(context.BatchSize))
        {
            ct.ThrowIfCancellationRequested();
            using var tx = await db.BeginTransactionAsync(ct);
            try
            {
                foreach (var row in batch)
                {
                    rowNum++;
                    var mappedRow = row;
                    if (!mappedRow.Any()) { result.RowsSkipped++; continue; }

                    try
                    {
                        var upsertResult = await UpsertRowAsync(db, tx, connType, context.TargetTable, mappedRow, context, ct);
                        result.RowsInserted += upsertResult.Inserted;
                        result.RowsUpdated += upsertResult.Updated;
                    }
                    catch (Exception ex) when (!ct.IsCancellationRequested)
                    {
                        await UndoRowAsync(db, tx, connType, ct);
                        HandleRowError(result, rowNum, null, ex, context.OnRowFailure);
                        if (context.OnRowFailure == "Fail") throw;
                    }
                }

                await tx.CommitAsync(ct);
            }
            catch
            {
                // The server may have ended the transaction already
                if (tx.Connection is not null)
                    await tx.RollbackAsync(CancellationToken.None);
                throw;
            }
        }

        return result;
    }

    private async Task<(int Inserted, int Updated)> UpsertRowAsync(
        IDbConnection db,
        IDbTransaction tx,
        string connType,
        string table,
        Dictionary<string, object?> row,
        ImportWriteContext context,
        CancellationToken ct)
    {
        var keyColumns = context.UpsertKeyColumns.Any()
            ? context.UpsertKeyColumns
            : context.ColumnMappings.Where(m => m.IsKeyColumn).Select(m => m.TargetColumn).ToList();

        if (!keyColumns.Any())
        {
            // No key defined → fall back to plain insert
            var cols = string.Join(", ", row.Keys.Select(c => QuoteIdentifier(connType, c)));
            var parms = string.Join(", ", row.Keys.Select(c => Param(row, c)));
            var insertSql = $"INSERT INTO {QuoteTable(connType, table)} ({cols}) VALUES ({parms})";
            var dp = Params(row);
            await db.ExecuteAsync(new CommandDefinition(RowSql(connType, insertSql), dp, tx,
                commandTimeout: context.CommandTimeoutSeconds, cancellationToken: ct));
            return (1, 0);
        }

        return connType switch
        {
            "SQLSERVER" or "MSSQL" => await SqlServerUpsertAsync(db, tx, table, row, keyColumns, context, ct),
            "MYSQL" or "MARIADB" => await MySqlUpsertAsync(db, tx, table, row, keyColumns, context, ct),
            "POSTGRESQL" or "POSTGRES" => await PostgresUpsertAsync(db, tx, table, row, keyColumns, context, ct),
            "SQLITE" => await SqliteUpsertAsync(db, tx, table, row, keyColumns, context, ct),
            _ => await SqlServerUpsertAsync(db, tx, table, row, keyColumns, context, ct)
        };
    }

    private async Task<(int, int)> SqlServerUpsertAsync(
        IDbConnection db, IDbTransaction tx, string table,
        Dictionary<string, object?> row, List<string> keys,
        ImportWriteContext context, CancellationToken ct)
    {
        static string Q(string c) => QuoteIdentifier("SQLSERVER", c);
        var allCols = row.Keys.ToList();
        var valueCols = allCols.Except(keys).ToList();

        var onMatch = valueCols.Any()
            ? "WHEN MATCHED THEN UPDATE SET " + string.Join(", ", valueCols.Select(c => $"t.{Q(c)} = s.{Q(c)}"))
            : "WHEN MATCHED THEN UPDATE SET t.[__noop__] = 0"; // forces MERGE to compile; real logic: do nothing

        if (!valueCols.Any()) onMatch = ""; // skip update if only key columns

        var colList = string.Join(", ", allCols.Select(Q));
        var valList = string.Join(", ", allCols.Select(c => $"s.{Q(c)}"));
        var onClause = string.Join(" AND ", keys.Select(k => $"t.{Q(k)} = s.{Q(k)}"));

        var sql = $@"MERGE INTO {QuoteTable("SQLSERVER", table)} AS t
USING (SELECT {string.Join(", ", allCols.Select(c => $"{Param(row, c)} AS {Q(c)}"))}) AS s
ON ({onClause})
{(valueCols.Any() ? onMatch : "")}
WHEN NOT MATCHED THEN INSERT ({colList}) VALUES ({valList})
OUTPUT $action;";

        var dp = Params(row);

        var action = await db.QueryFirstOrDefaultAsync<string>(
            new CommandDefinition(sql, dp, tx, commandTimeout: context.CommandTimeoutSeconds, cancellationToken: ct));

        return action == "INSERT" ? (1, 0) : (0, 1);
    }

    private async Task<(int, int)> MySqlUpsertAsync(
        IDbConnection db, IDbTransaction tx, string table,
        Dictionary<string, object?> row, List<string> keys,
        ImportWriteContext context, CancellationToken ct)
    {
        var allCols = row.Keys.ToList();
        var valueCols = allCols.Except(keys).ToList();

        static string Q(string c) => QuoteIdentifier("MYSQL", c);
        var colList = string.Join(", ", allCols.Select(Q));
        var parmList = string.Join(", ", allCols.Select(c => Param(row, c)));
        var updateSet = valueCols.Any()
            ? "ON DUPLICATE KEY UPDATE " + string.Join(", ", valueCols.Select(c => $"{Q(c)} = VALUES({Q(c)})"))
            : $"ON DUPLICATE KEY UPDATE {Q(keys[0])} = {Q(keys[0])}";

        var sql = $"INSERT INTO {QuoteTable("MYSQL", table)} ({colList}) VALUES ({parmList}) {updateSet}";

        var dp = Params(row);

        var rowsAffected = await db.ExecuteAsync(
            new CommandDefinition(sql, dp, tx, commandTimeout: context.CommandTimeoutSeconds, cancellationToken: ct));

        // MySQL returns 1 for insert, 2 for update
        return rowsAffected == 1 ? (1, 0) : (0, 1);
    }

    private async Task<(int, int)> PostgresUpsertAsync(
        IDbConnection db, IDbTransaction tx, string table,
        Dictionary<string, object?> row, List<string> keys,
        ImportWriteContext context, CancellationToken ct)
    {
        var allCols = row.Keys.ToList();
        var valueCols = allCols.Except(keys).ToList();

        static string Q(string c) => QuoteIdentifier("POSTGRESQL", c);
        var colList = string.Join(", ", allCols.Select(Q));
        var parmList = string.Join(", ", allCols.Select(c => Param(row, c)));
        var keyList = string.Join(", ", keys.Select(Q));

        string conflictAction;
        if (valueCols.Any())
        {
            conflictAction = "DO UPDATE SET " + string.Join(", ", valueCols.Select(c => $"{Q(c)} = EXCLUDED.{Q(c)}"));
        }
        else
        {
            conflictAction = "DO NOTHING";
        }

        var sql = $@"INSERT INTO {QuoteTable("POSTGRESQL", table)} ({colList}) VALUES ({parmList})
ON CONFLICT ({keyList}) {conflictAction}
RETURNING xmax";

        var dp = Params(row);

        var xmax = await db.QueryFirstOrDefaultAsync<long?>(
            new CommandDefinition(RowSql("POSTGRESQL", sql), dp, tx, commandTimeout: context.CommandTimeoutSeconds, cancellationToken: ct));

        // xmax = 0 means INSERT, non-zero means UPDATE
        return xmax == 0 ? (1, 0) : (0, 1);
    }

    private async Task<(int, int)> SqliteUpsertAsync(
        IDbConnection db, IDbTransaction tx, string table,
        Dictionary<string, object?> row, List<string> keys,
        ImportWriteContext context, CancellationToken ct)
    {
        var allCols = row.Keys.ToList();
        var valueCols = allCols.Except(keys).ToList();

        static string Q(string c) => QuoteIdentifier("SQLITE", c);
        var colList = string.Join(", ", allCols.Select(Q));
        var parmList = string.Join(", ", allCols.Select(c => Param(row, c)));
        var keyList = string.Join(", ", keys.Select(Q));

        string conflictAction;
        if (valueCols.Any())
        {
            conflictAction = "DO UPDATE SET " + string.Join(", ", valueCols.Select(c => $"{Q(c)} = excluded.{Q(c)}"));
        }
        else
        {
            conflictAction = "DO NOTHING";
        }

        var dp = Params(row);

        // SQLite has no built-in way to distinguish insert vs update from an
        // INSERT...ON CONFLICT statement, so check existence first under the same transaction.
        var whereClause = string.Join(" AND ", keys.Select(k => $"{Q(k)} = {Param(row, k)}"));
        var existsSql = $"SELECT COUNT(*) FROM {QuoteTable("SQLITE", table)} WHERE {whereClause}";
        var existedBefore = await db.ExecuteScalarAsync<long>(new CommandDefinition(existsSql, dp, tx,
            commandTimeout: context.CommandTimeoutSeconds, cancellationToken: ct)) > 0;

        // SQLite (3.24+, bundled with Microsoft.Data.Sqlite) supports upsert via
        // INSERT ... ON CONFLICT ... DO UPDATE.
        var sql = $@"INSERT INTO {QuoteTable("SQLITE", table)} ({colList}) VALUES ({parmList})
ON CONFLICT ({keyList}) {conflictAction}";

        await db.ExecuteAsync(new CommandDefinition(sql, dp, tx,
            commandTimeout: context.CommandTimeoutSeconds, cancellationToken: ct));

        return existedBefore ? (0, 1) : (1, 0);
    }

    // Schema Queries

    private static string SqlServerSchemaQuery(string? schema, string table) => $@"
        SELECT
            c.COLUMN_NAME AS ColumnName,
            c.DATA_TYPE AS DataType,
            c.IS_NULLABLE AS IsNullable,
            COALESCE(pk.is_pk, 0) AS IsPrimaryKey,
            c.CHARACTER_MAXIMUM_LENGTH AS MaxLength,
            c.NUMERIC_PRECISION AS Precision,
            c.NUMERIC_SCALE AS Scale
        FROM INFORMATION_SCHEMA.COLUMNS c
        LEFT JOIN (
            SELECT kcu.COLUMN_NAME, 1 AS is_pk
            FROM INFORMATION_SCHEMA.TABLE_CONSTRAINTS tc
            JOIN INFORMATION_SCHEMA.KEY_COLUMN_USAGE kcu
                ON tc.CONSTRAINT_NAME = kcu.CONSTRAINT_NAME
            WHERE tc.CONSTRAINT_TYPE = 'PRIMARY KEY'
              AND kcu.TABLE_NAME = '{EscapeString(table)}'
              {(!string.IsNullOrWhiteSpace(schema) ? $"AND kcu.TABLE_SCHEMA = '{EscapeString(schema)}'" : "")}
        ) pk ON c.COLUMN_NAME = pk.COLUMN_NAME
        WHERE c.TABLE_NAME = '{EscapeString(table)}'
          {(!string.IsNullOrWhiteSpace(schema) ? $"AND c.TABLE_SCHEMA = '{EscapeString(schema)}'" : "")}
        ORDER BY c.ORDINAL_POSITION";

    private static string MySqlSchemaQuery(string table) => $@"
        SELECT
            COLUMN_NAME AS ColumnName,
            DATA_TYPE AS DataType,
            IS_NULLABLE AS IsNullable,
            IF(COLUMN_KEY = 'PRI', 1, 0) AS IsPrimaryKey,
            CHARACTER_MAXIMUM_LENGTH AS MaxLength,
            NUMERIC_PRECISION AS Precision,
            NUMERIC_SCALE AS Scale
        FROM INFORMATION_SCHEMA.COLUMNS
        WHERE TABLE_NAME = '{EscapeString(table)}'
        ORDER BY ORDINAL_POSITION";

    private static string PostgresSchemaQuery(string? schema, string table) => $@"
        SELECT
            a.attname AS ColumnName,
            pg_catalog.format_type(a.atttypid, a.atttypmod) AS DataType,
            CASE WHEN a.attnotnull THEN 'NO' ELSE 'YES' END AS IsNullable,
            CASE WHEN pk.attname IS NOT NULL THEN 1 ELSE 0 END AS IsPrimaryKey,
            NULL AS MaxLength,
            NULL AS Precision,
            NULL AS Scale
        FROM pg_catalog.pg_attribute a
        JOIN pg_catalog.pg_class c ON c.oid = a.attrelid
        JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
        LEFT JOIN (
            SELECT pa.attname
            FROM pg_index pi
            JOIN pg_attribute pa ON pa.attrelid = pi.indrelid AND pa.attnum = ANY(pi.indkey)
            WHERE pi.indisprimary AND pi.indrelid = c.oid
        ) pk ON pk.attname = a.attname
        WHERE c.relname = '{EscapeString(table)}'
          AND n.nspname = '{EscapeString(schema ?? "public")}'
          AND a.attnum > 0
          AND NOT a.attisdropped
        ORDER BY a.attnum";

    private static bool IsTruthy(object? value) => value switch
    {
        null or DBNull => false,
        bool b => b,
        _ => Convert.ToInt64(value) > 0
    };

    private static string SqliteSchemaQuery(string table) => $@"
        SELECT
            ti.name AS ColumnName,
            ti.type AS DataType,
            CASE WHEN ti.""notnull"" = 0 THEN 'YES' ELSE 'NO' END AS IsNullable,
            ti.pk AS IsPrimaryKey,
            NULL AS MaxLength,
            NULL AS Precision,
            NULL AS Scale
        FROM pragma_table_info('{EscapeString(table)}') ti
        ORDER BY ti.cid";

    // Helpers

    private DbConnection OpenConnection(Connection connection)
    {
        if (RecordConnection.Supports(connection.Type))
            throw new InvalidOperationException($"{connection.Type} supports Insert new only and Always insert.");

        var cs = _encryptionService.IsEncrypted(connection.ConnectionString)
            ? _encryptionService.Decrypt(connection.ConnectionString)
            : connection.ConnectionString;

        return connection.Type.ToUpperInvariant() switch
        {
            "SQLSERVER" or "MSSQL" => new SqlConnection(cs),
            "MYSQL" or "MARIADB" => new MySqlConnection(cs),
            "POSTGRESQL" or "POSTGRES" => new NpgsqlConnection(cs),
            // Sqlite target points at a dedicated staging file chosen by the caller -
            // never Reef's own app database.
            "SQLITE" => new SqliteConnection(cs),
            _ => new SqlConnection(cs)
        };
    }

    private static async Task<bool> TryUpdateAsync(
        IDbConnection db, IDbTransaction tx, string table, string connType,
        Dictionary<string, object?> row, ImportWriteContext context, CancellationToken ct)
    {
        var keys = context.UpsertKeyColumns;
        if (!keys.Any()) return false;

        var valueCols = row.Keys.Except(keys).ToList();
        if (!valueCols.Any()) return false;

        var setClause = string.Join(", ", valueCols.Select(c => $"{QuoteIdentifier(connType, c)} = {Param(row, c)}"));
        var whereClause = string.Join(" AND ", keys.Select(k => $"{QuoteIdentifier(connType, k)} = {Param(row, k)}"));
        var sql = $"UPDATE {QuoteTable(connType, table)} SET {setClause} WHERE {whereClause}";

        var dp = Params(row);

        var affected = await db.ExecuteAsync(new CommandDefinition(sql, dp, tx,
            commandTimeout: context.CommandTimeoutSeconds, cancellationToken: ct));

        return affected > 0;
    }

    private static async Task<bool> TableExistsAsync(IDbConnection db, string connType, string? schema, string table, CancellationToken ct)
    {
        var sql = connType.ToUpperInvariant() switch
        {
            "MYSQL" or "MARIADB" => $"SELECT COUNT(*) FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_NAME = '{EscapeString(table)}'",
            "POSTGRESQL" or "POSTGRES" =>
                $"SELECT COUNT(*) FROM pg_tables WHERE tablename = '{EscapeString(table)}' AND schemaname = '{EscapeString(schema ?? "public")}'",
            "SQLITE" =>
                $"SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name = '{EscapeString(table)}'",
            _ => $"SELECT COUNT(*) FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_NAME = '{EscapeString(table)}'" +
                 (!string.IsNullOrWhiteSpace(schema) ? $" AND TABLE_SCHEMA = '{EscapeString(schema)}'" : "")
        };

        var count = await db.ExecuteScalarAsync<int>(new CommandDefinition(sql, commandTimeout: 10, cancellationToken: ct));
        return count > 0;
    }

    private static void HandleRowError(ImportBatchResult result, int rowNum, string? reefId, Exception ex, string strategy)
    {
        var error = new ImportRowError
        {
            RowNumber = rowNum,
            ReefId = reefId,
            ErrorMessage = ex.Message,
            ErrorType = ClassifyException(ex)
        };

        result.Errors.Add(error);
        result.RowsFailed++;

        Log.Debug("Row {RowNum} failed with {FailureType}", rowNum, error.ErrorType);
    }

    private static bool IsConstraintViolation(Exception ex) => ex switch
    {
        SqlException se => se.Number is 2601 or 2627,
        MySqlException me => me.Number is 1062,
        PostgresException pe => pe.SqlState == "23505",
        SqliteException sqe => sqe.SqliteExtendedErrorCode is 1555 or 2067, // Primary key and unique, not a check or a foreign key
        _ => ex.Message.Contains("duplicate", StringComparison.OrdinalIgnoreCase)
             || ex.Message.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase)
             || ex.Message.Contains("PRIMARY KEY", StringComparison.OrdinalIgnoreCase)
    };

    private static string ClassifyException(Exception ex) => ex switch
    {
        SqlException se when se.Number is 2601 or 2627 => "Constraint",
        MySqlException me when me.Number == 1062 => "Constraint",
        PostgresException pe when pe.SqlState == "23505" => "Constraint",
        SqliteException sqe when sqe.SqliteErrorCode is 19 or 1555 => "Constraint",
        SqlException se when se.Number == -2 => "Timeout",
        MySqlException me when me.IsTransient => "Timeout",
        SqliteException sqe when sqe.SqliteErrorCode == 5 => "Timeout", // SQLITE_BUSY
        _ when ex.Message.Contains("timeout", StringComparison.OrdinalIgnoreCase) => "Timeout",
        _ when ex.Message.Contains("type", StringComparison.OrdinalIgnoreCase) => "Type",
        _ => "Unknown"
    };

    // column names can hold characters a parameter name cannot, so parameters are numbered by column position
    private static string Param(Dictionary<string, object?> row, string column) =>
        $"@p{row.Keys.Select((key, index) => (key, index)).First(k => string.Equals(k.key, column, StringComparison.OrdinalIgnoreCase)).index}";

    private static DynamicParameters Params(Dictionary<string, object?> row)
    {
        var parameters = new DynamicParameters();
        foreach (var (value, index) in row.Values.Select((value, index) => (value, index)))
            parameters.Add($"p{index}", value ?? DBNull.Value);
        return parameters;
    }

    private static string QuoteIdentifier(string connType, string name) => connType.ToUpperInvariant() switch
    {
        "MYSQL" or "MARIADB" => $"`{name.Replace("`", "``")}`",
        "POSTGRESQL" or "POSTGRES" or "SQLITE" => $"\"{name.Replace("\"", "\"\"")}\"",
        _ => $"[{name.Replace("]", "]]")}]"
    };

    private static string QuoteTable(string connType, string tableName)
    {
        var (schema, table) = ParseTableName(tableName);
        var quotedTable = QuoteIdentifier(connType, table);
        return string.IsNullOrWhiteSpace(schema)
            ? quotedTable
            : $"{QuoteIdentifier(connType, schema)}.{quotedTable}";
    }

    private static (string? Schema, string Table) ParseTableName(string tableName)
    {
        var parts = tableName.Split('.', 2);
        return parts.Length == 2 ? (parts[0].Trim('[', ']', '`', '"'), parts[1].Trim('[', ']', '`', '"'))
                                 : (null, tableName.Trim('[', ']', '`', '"'));
    }

    private static string EscapeString(string s) => s.Replace("'", "''");
}
