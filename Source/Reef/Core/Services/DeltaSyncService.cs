using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Dapper;
using Microsoft.Data.Sqlite;
using Reef.Core.Models;
using Reef.Core.Workflows.Models;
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
        Dictionary<object, (string? Id, string Hash)>? older = null;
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
            var known = previousHashes.TryGetValue(reefId, out var previousHash);
            if (previousHash != hash && previousHashes.Count > 0)
            {
                var old = (older ??= Older(rows, columns, config))[row];
                if (!known && old.Id is not null && old.Id != reefId && previousHashes.Remove(old.Id, out previousHash))
                {
                    known = true;
                    previousHashes[reefId] = previousHash;
                    result.ReplacedReefIds.Add(old.Id);
                }
                if (previousHash == old.Hash)
                    previousHash = hash;
            }
            if (!known)
                result.NewRows.Add(row);
            else if (previousHash == hash || legacyImportHashes && LegacyImportHash(row, config.HashAlgorithm) == previousHash)
                result.UnchangedRows.Add(row);
            else
            {
                result.ChangedRows.Add(row);
                result.PreviousHashes[reefId] = previousHash!;
            }
        }

        // Without a single readable id the source itself may be wrong, so nothing counts as deleted
        var missing = previousHashes.Keys.Except(result.NewHashState.Keys).ToList();
        if (config.IncludeDeleted && result.NewHashState.Count > 0)
            result.DeletedReefIds = missing;
        else
            result.NotMatchedReefIds = missing;

        ExecutionLogContext.Event("DeltaSync.Compared").Write(
            result.SkippedRows.Count > 0 ? Serilog.Events.LogEventLevel.Warning : Serilog.Events.LogEventLevel.Information,
            "Smart Sync compared {New} new, {Changed} changed, {Deleted} deleted, {NotMatched} not matched, {Unchanged} unchanged and {Skipped} skipped rows",
            result.NewRows.Count, result.ChangedRows.Count, result.DeletedReefIds.Count, result.NotMatchedReefIds.Count, result.UnchangedRows.Count, result.SkippedRows.Count);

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
        // One transaction, so a run that breaks here leaves the old state
        await using var db = new SqliteConnection(_connectionString);
        await db.OpenAsync();
        await using var transaction = await db.BeginTransactionAsync();
        await UpdateHashStateAsync(db, transaction, profileId, executionId, deltaSyncResult.NewHashState, scope);
        await MarkDeletedRowsAsync(db, transaction, profileId, executionId, deltaSyncResult.DeletedReefIds.Concat(deltaSyncResult.ReplacedReefIds), scope);
        await transaction.CommitAsync();

        ExecutionLogContext.Event("DeltaSync.Committed").Debug("Saved state for {RowCount} rows", deltaSyncResult.NewHashState.Count);
    }

    // Puts back what a paused run saved, unless a later run saved something newer
    public async Task ReleaseAsync(string scope, IEnumerable<KeyValuePair<string, SyncReservedRow>> rows)
    {
        await using var db = new SqliteConnection(_connectionString);
        await db.OpenAsync();
        await using var transaction = await db.BeginTransactionAsync();
        foreach (var (id, row) in rows)
        {
            var sql = row switch
            {
                { Hash: null } => "UPDATE DeltaSyncState SET IsDeleted = 0, DeletedAt = NULL WHERE Scope = @scope AND ReefId = @id AND IsDeleted = 1",
                { PreviousHash: null } => "DELETE FROM DeltaSyncState WHERE Scope = @scope AND ReefId = @id AND RowHash = @Hash AND IsDeleted = 0",
                _ => "UPDATE DeltaSyncState SET RowHash = @PreviousHash WHERE Scope = @scope AND ReefId = @id AND RowHash = @Hash AND IsDeleted = 0"
            };
            await db.ExecuteAsync(sql, new { scope, id, row.Hash, row.PreviousHash }, transaction);
        }
        await transaction.CommitAsync();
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
    private static async Task UpdateHashStateAsync(
        SqliteConnection db,
        DbTransaction transaction,
        int profileId,
        int executionId,
        Dictionary<string, string> newHashState,
        string? scope)
    {
        foreach (var (reefId, hash) in newHashState)
        {
            var values = new { ProfileId = Owner(profileId, scope), Scope = scope, ReefId = reefId, Hash = hash, ExecutionId = scope is null ? executionId : (int?)null };
            var updated = await db.ExecuteAsync(
                @"UPDATE DeltaSyncState 
                  SET RowHash = @Hash, 
                      LastSeenExecutionId = @ExecutionId,
                      LastSeenAt = datetime('now'),
                      IsDeleted = 0,
                      DeletedAt = NULL
                  WHERE ProfileId IS @ProfileId AND Scope IS @Scope AND ReefId = @ReefId", values, transaction);
            if (updated == 0)
                await db.ExecuteAsync(
                    @"INSERT INTO DeltaSyncState 
                      (ProfileId, Scope, ReefId, RowHash, LastSeenExecutionId, FirstSeenAt, LastSeenAt)
                      VALUES (@ProfileId, @Scope, @ReefId, @Hash, @ExecutionId, datetime('now'), datetime('now'))", values, transaction);
        }
    }

    /// <summary>
    /// Mark rows as deleted
    /// </summary>
    private static async Task MarkDeletedRowsAsync(
        SqliteConnection db,
        DbTransaction transaction,
        int profileId,
        int executionId,
        IEnumerable<string> deletedReefIds,
        string? scope)
    {
        foreach (var reefId in deletedReefIds)
        {
            await db.ExecuteAsync(
                @"UPDATE DeltaSyncState 
                  SET IsDeleted = 1, 
                      DeletedAt = datetime('now'),
                      LastSeenExecutionId = @ExecutionId
                  WHERE ProfileId IS @ProfileId AND Scope IS @Scope AND ReefId = @ReefId",
                new { ProfileId = Owner(profileId, scope), Scope = scope, ReefId = reefId, ExecutionId = scope is null ? executionId : (int?)null }, transaction);
        }
    }

    /// <summary>
    /// Clean up old hash state based on retention policy
    /// </summary>
    public async Task CleanupOldStateAsync(int profileId, int retentionDays, string? scope = null, bool deletedOnly = true)
    {
        using var db = new SqliteConnection(_connectionString);

        var cutoffDate = DateTime.UtcNow.AddDays(-retentionDays);

        var deleted = await db.ExecuteAsync(
            @"DELETE FROM DeltaSyncState 
              WHERE ProfileId IS @ProfileId AND Scope IS @Scope 
              AND LastSeenAt < @CutoffDate
              AND (IsDeleted = 1 OR NOT @DeletedOnly)",
            new { DeletedOnly = deletedOnly, ProfileId = Owner(profileId, scope), Scope = scope, CutoffDate = cutoffDate.ToString("yyyy-MM-dd HH:mm:ss") });

        if (deleted > 0)
        {
            Log.Information("Cleaned up {Count} old delta sync records for profile {ProfileId}",
                deleted, profileId);
        }
    }

    // Ids and hashes as saved before they stopped following the server language
    private Dictionary<object, (string? Id, string Hash)> Older(List<Dictionary<string, object>> rows, string[] columns, DeltaSyncConfig config)
    {
        var copies = rows.Select(r => new Dictionary<string, object>(r.Where(c => c.Key != DeltaSyncIdentityService.RowHashColumn))).ToList();
        var sources = copies.Zip(rows).ToDictionary(p => (object)p.First, p => p.Second, ReferenceEqualityComparer.Instance);
        var older = new Dictionary<object, (string? Id, string Hash)>(ReferenceEqualityComparer.Instance);
        foreach (var (copy, id, hash) in identities.ResolveRows(copies, columns, config, CultureInfo.CurrentCulture))
            older[sources[copy]] = (id, hash);
        return older;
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
