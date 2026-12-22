using System.Security.Cryptography;
using System.Text;
using Dapper;
using Microsoft.Data.Sqlite;
using Reef.Core.Models;
using Serilog;

namespace Reef.Core.Services;

/// <summary>
/// Service for managing delta sync operations; handles hash calculation, comparison, and state management
/// </summary>
public class DeltaSyncService(DatabaseConfig config, DeltaSyncIdentityService identities)
{
    private readonly string _connectionString = config.ConnectionString;

    private static int? Owner(int profileId, string? scope) => scope is null ? profileId : null;

    /// <summary>
    /// Process query results and determine deltas
    /// </summary>
    public async Task<DeltaSyncResult> ProcessDeltaAsync(
        int profileId,
        List<Dictionary<string, object>> rows,
        DeltaSyncConfig config,
        string? scope = null,
        bool legacyImportHashes = false)
    {
        var columns = config.KeyColumns;
        if (columns.Any(string.IsNullOrWhiteSpace) || columns.Distinct(StringComparer.OrdinalIgnoreCase).Count() != columns.Length)
            throw new InvalidOperationException("Choose distinct nonempty key columns");

        var previousHashes = await GetPreviousHashStateAsync(profileId, scope);
        var result = new DeltaSyncResult();
        foreach (var (row, reefId, hash) in identities.ResolveRows(rows, columns, config))
        {
            if (reefId is null)
            {
                result.SkippedRows.Add((row, "Empty id"));
                continue;
            }

            if (!result.NewHashState.TryAdd(reefId, hash) && config.DuplicateStrategy != "CompositeHash")
            {
                if (config.DuplicateStrategy != "Skip")
                    throw new InvalidOperationException("Delta sync failed: Duplicate row identity");
                result.SkippedRows.Add((row, "Duplicate id"));
                continue;
            }

            result.TotalRowsProcessed++;
            if (!previousHashes.TryGetValue(reefId, out var previousHash))
                result.NewRows.Add(row);
            else if (previousHash == hash || legacyImportHashes && LegacyImportHash(row, config.HashAlgorithm) == previousHash)
                result.UnchangedRows.Add(row);
            else
                result.ChangedRows.Add(row);
        }

        result.DeletedReefIds = previousHashes.Keys.Except(result.NewHashState.Keys).ToList();

        Log.Debug(
            "Delta sync for profile {ProfileId} prepared: {New} new, {Changed} changed, {Deleted} deleted, {Unchanged} unchanged (hashes NOT committed yet)",
            profileId, result.NewRows.Count, result.ChangedRows.Count,
            result.DeletedReefIds.Count, result.UnchangedRows.Count);

        return result;
    }

    /// <summary>
    /// Commit delta sync hash state after successful execution; this should ONLY be called AFTER transformation and destination write have completed successfully
    /// </summary>
    public async Task CommitDeltaSyncAsync(
        int profileId,
        int executionId,
        DeltaSyncResult deltaSyncResult,
        string? scope = null)
    {
        Log.Debug("Delta sync: Committing state for profile {ProfileId}, execution {ExecutionId}, StateCount={StateCount}",
            profileId, executionId, deltaSyncResult.NewHashState.Count);

        // Update hash state for all current rows
        await UpdateHashStateAsync(profileId, executionId, deltaSyncResult.NewHashState, scope);

        // Mark deleted rows
        if (deltaSyncResult.DeletedReefIds.Any())
        {
            await MarkDeletedRowsAsync(profileId, executionId, deltaSyncResult.DeletedReefIds, scope);
        }

        Log.Debug("Delta sync: State committed successfully for profile {ProfileId}", profileId);
    }

    /// <summary>
    /// Get previous hash state for a profile
    /// </summary>
    public async Task<Dictionary<string, string>> GetPreviousHashStateAsync(int profileId, string? scope = null)
    {
        using var db = new SqliteConnection(_connectionString);

        var rows = await db.QueryAsync<(string ReefId, string RowHash)>(
            @"SELECT ReefId, RowHash 
              FROM DeltaSyncState 
              WHERE ProfileId IS @ProfileId AND Scope IS @Scope AND IsDeleted = 0",
            new { ProfileId = Owner(profileId, scope), Scope = scope });

        return rows.ToDictionary(r => r.ReefId, r => r.RowHash);
    }

    /// <summary>
    /// Update hash state after execution
    /// </summary>
    public async Task UpdateHashStateAsync(
        int profileId,
        int executionId,
        Dictionary<string, string> newHashState,
        string? scope = null)
    {
        using var db = new SqliteConnection(_connectionString);
        await db.OpenAsync();

        Log.Debug("UpdateHashStateAsync: Saving {Count} hash entries for profile {ProfileId}, execution {ExecutionId}",
            newHashState.Count, profileId, executionId);

        using var transaction = await db.BeginTransactionAsync();
        try
        {
            // Process in batches for large datasets
            const int batchSize = 1000;
            var entries = newHashState.ToList();

            for (int i = 0; i < entries.Count; i += batchSize)
            {
                var batch = entries.Skip(i).Take(batchSize).ToList();

                foreach (var (reefId, hash) in batch)
                {
                    // Check if row exists
                    var existingId = await db.ExecuteScalarAsync<long?>(
                        @"SELECT Id FROM DeltaSyncState 
                          WHERE ProfileId IS @ProfileId AND Scope IS @Scope AND ReefId = @ReefId",
                        new { ProfileId = Owner(profileId, scope), Scope = scope, ReefId = reefId }, transaction);

                    Log.Debug("UpdateHashStateAsync: ReefId='{ReefId}', Hash='{Hash}', Exists={Exists}",
                        reefId, hash?.Substring(0, 8) + "...", existingId.HasValue);

                    if (existingId.HasValue)
                    {
                        // Update existing row
                        await db.ExecuteAsync(
                            @"UPDATE DeltaSyncState 
                              SET RowHash = @Hash, 
                                  LastSeenExecutionId = @ExecutionId,
                                  LastSeenAt = datetime('now'),
                                  IsDeleted = 0,
                                  DeletedAt = NULL
                              WHERE Id = @Id",
                            new { Id = existingId.Value, Hash = hash, ExecutionId = scope is null ? executionId : (int?)null },
                            transaction);
                    }
                    else
                    {
                        // Insert new row
                        await db.ExecuteAsync(
                            @"INSERT INTO DeltaSyncState 
                              (ProfileId, Scope, ReefId, RowHash, LastSeenExecutionId, FirstSeenAt, LastSeenAt)
                              VALUES (@ProfileId, @Scope, @ReefId, @Hash, @ExecutionId, datetime('now'), datetime('now'))",
                            new { ProfileId = Owner(profileId, scope), Scope = scope, ReefId = reefId, Hash = hash, ExecutionId = scope is null ? executionId : (int?)null },
                            transaction);
                    }
                }
            }

            await transaction.CommitAsync();
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            Log.Error(ex, "Failed to update hash state for profile {ProfileId}: {ErrorMessage}", profileId, ex.Message);
            throw;
        }
    }

    /// <summary>
    /// Mark rows as deleted
    /// </summary>
    public async Task MarkDeletedRowsAsync(
        int profileId,
        int executionId,
        IEnumerable<string> deletedReefIds,
        string? scope = null)
    {
        using var db = new SqliteConnection(_connectionString);

        foreach (var reefId in deletedReefIds)
        {
            await db.ExecuteAsync(
                @"UPDATE DeltaSyncState 
                  SET IsDeleted = 1, 
                      DeletedAt = datetime('now'),
                      LastSeenExecutionId = @ExecutionId
                  WHERE ProfileId IS @ProfileId AND Scope IS @Scope AND ReefId = @ReefId",
                new { ProfileId = Owner(profileId, scope), Scope = scope, ReefId = reefId, ExecutionId = scope is null ? executionId : (int?)null });
        }
    }


    /// <summary>
    /// Clean up old hash state based on retention policy
    /// </summary>
    public async Task CleanupOldStateAsync(int profileId, int retentionDays, string? scope = null)
    {
        using var db = new SqliteConnection(_connectionString);

        var cutoffDate = DateTime.UtcNow.AddDays(-retentionDays);

        var deleted = await db.ExecuteAsync(
            @"DELETE FROM DeltaSyncState 
              WHERE ProfileId IS @ProfileId AND Scope IS @Scope 
              AND LastSeenAt < @CutoffDate
              AND IsDeleted = 1",
            new { ProfileId = Owner(profileId, scope), Scope = scope, CutoffDate = cutoffDate.ToString("yyyy-MM-dd HH:mm:ss") });

        if (deleted > 0)
        {
            Log.Information("Cleaned up {Count} old delta sync records for profile {ProfileId}",
                deleted, profileId);
        }
    }

    private static string LegacyImportHash(Dictionary<string, object> row, string algorithm)
    {
        var text = new StringBuilder();
        foreach (var key in row.Keys.Order())
            text.Append($"{key}={row[key]};");
        var bytes = Encoding.UTF8.GetBytes(text.ToString());
        return Convert.ToHexString(algorithm.Equals("MD5", StringComparison.OrdinalIgnoreCase)
            ? MD5.HashData(bytes)
            : SHA256.HashData(bytes));
    }
}
