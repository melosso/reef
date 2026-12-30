using Reef.Core.Database;
using Dapper;
using Microsoft.Data.Sqlite;
using Reef.Core.Models;
using Reef.Core.Secrets;
using Reef.Core.Security;
using Serilog;
using System.Data.Common;
using System.Diagnostics;
using Reef.Core.Messaging;
using Reef.Core.Messaging.Contracts;

namespace Reef.Core.Services;

/// <summary>
/// Service for managing database connections
/// </summary>
public class ConnectionService
{
    private readonly string _connectionString;
    private readonly EncryptionService _encryptionService;
    private readonly HashValidator _hashValidator;
    private readonly DatabaseConnections _databases;
    private readonly MessageBrokers _brokers;
    private readonly ConnectionSecrets _secrets;

    public ConnectionService(
        DatabaseConfig config,
        EncryptionService encryptionService,
        HashValidator hashValidator,
        DatabaseConnections databases,
        MessageBrokers brokers,
        ConnectionSecrets secrets)
    {
        _connectionString = config.ConnectionString;
        _encryptionService = encryptionService;
        _hashValidator = hashValidator;
        _databases = databases;
        _brokers = brokers;
        _secrets = secrets;
    }

    /// <summary>
    /// Get all connections
    /// </summary>
    public async Task<List<Connection>> GetAllAsync(CancellationToken ct = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(ct);

        const string sql = "SELECT * FROM Connections ORDER BY Name";
        var connections = await connection.QueryAsync<Connection>(new CommandDefinition(sql, cancellationToken: ct));
        return connections.ToList();
    }

    /// <summary>
    /// Get connection by ID
    /// </summary>
    public async Task<Connection?> GetByIdAsync(int id, CancellationToken ct = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(ct);

        const string sql = "SELECT * FROM Connections WHERE Id = @Id";
        return await connection.QueryFirstOrDefaultAsync<Connection>(new CommandDefinition(sql, new { Id = id }, cancellationToken: ct));
    }

    /// <summary>
    /// Get connection by name
    /// </summary>
    public async Task<Connection?> GetByNameAsync(string name, CancellationToken ct = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(ct);

        const string sql = "SELECT * FROM Connections WHERE Name = @Name";
        return await connection.QueryFirstOrDefaultAsync<Connection>(new CommandDefinition(sql, new { Name = name }, cancellationToken: ct));
    }

    /// <summary>
    /// Create a new connection
    /// </summary>
    public async Task<int> CreateAsync(Connection conn, int? createdByUserId, CancellationToken ct = default)
    {
        conn.Tags ??= ""; // column is NOT NULL DEFAULT ''

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(ct);

        conn.Tags ??= "";

        // Encrypt connection string if not already encrypted
        if (!_encryptionService.IsEncrypted(conn.ConnectionString))
        {
            conn.ConnectionString = _encryptionService.Encrypt(conn.ConnectionString);
        }

        // Compute hash for tamper detection
        conn.Hash = _hashValidator.ComputeHash(new
        {
            conn.Name,
            conn.Type,
            conn.ConnectionString,
            conn.Tags
        });

        conn.CreatedBy = createdByUserId;
        conn.CreatedAt = DateTime.UtcNow;
        conn.UpdatedAt = DateTime.UtcNow;

        const string sql = @"
            INSERT INTO Connections (Name, Type, ConnectionString, IsActive, Tags, Hash, CreatedAt, UpdatedAt, CreatedBy)
            VALUES (@Name, @Type, @ConnectionString, @IsActive, @Tags, @Hash, @CreatedAt, @UpdatedAt, @CreatedBy);
            SELECT last_insert_rowid();
        ";

        var id = await connection.ExecuteScalarAsync<int>(new CommandDefinition(sql, conn, cancellationToken: ct));
        Log.Information("Created connection {Name} (ID: {Id})", conn.Name, id);
        return id;
    }

    /// <summary>
    /// Update an existing connection
    /// </summary>
    public async Task<bool> UpdateAsync(Connection conn, CancellationToken ct = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(ct);

        conn.Tags ??= "";

        // Encrypt connection string if not already encrypted
        if (!_encryptionService.IsEncrypted(conn.ConnectionString))
        {
            conn.ConnectionString = _encryptionService.Encrypt(conn.ConnectionString);
        }

        // Recompute hash
        conn.Hash = _hashValidator.ComputeHash(new
        {
            conn.Name,
            conn.Type,
            conn.ConnectionString,
            conn.Tags
        });

        conn.UpdatedAt = DateTime.UtcNow;

        const string sql = @"
            UPDATE Connections
            SET Name = @Name, Type = @Type, ConnectionString = @ConnectionString,
                IsActive = @IsActive, Tags = @Tags, Hash = @Hash, UpdatedAt = @UpdatedAt
            WHERE Id = @Id
        ";

        var rowsAffected = await connection.ExecuteAsync(new CommandDefinition(sql, conn, cancellationToken: ct));
        Log.Information("Updated connection {Name} (ID: {Id})", conn.Name, conn.Id);
        return rowsAffected > 0;
    }

    /// <summary>
    /// Delete a connection
    /// </summary>
    public Task<bool> DeleteAsync(int id, CancellationToken ct = default) =>
        WorkflowUse.DeleteAsync(_connectionString, "Connections", id, ct);

    /// <summary>
    /// Create a database connection for production use by connection ID; includes enhanced error handling for decryption failures
    /// </summary>
    public async Task<DbConnection> CreateDatabaseConnectionAsync(int connectionId, CancellationToken ct = default)
    {
        var conn = await GetByIdAsync(connectionId, ct);
        if (conn == null)
        {
            throw new InvalidOperationException($"Connection with ID {connectionId} not found");
        }

        if (!conn.IsActive)
        {
            throw new InvalidOperationException($"Connection '{conn.Name}' is not active");
        }

        try
        {
            return await _databases.CreateAsync(conn.Type, conn.ConnectionString, ct);
        }
        catch (System.Security.Cryptography.CryptographicException ex)
        {
            Log.Error(ex, "Decryption failed for connection {ConnectionId} ({ConnectionName}). " +
                         "Possible causes: encryption key mismatch, corrupted connection string, or tampered data.",
                connectionId, conn.Name);

            throw new InvalidOperationException(
                $"Failed to decrypt connection string for '{conn.Name}' (ID: {connectionId}). " +
                "This may indicate a security issue or encryption key mismatch. " +
                "Please verify the REEF_ENCRYPTION_KEY environment variable and connection integrity.",
                ex);
        }
    }

    /// <summary>
    /// Create a database connection for production use by connection name; includes enhanced error handling for decryption failures
    /// </summary>
    public async Task<DbConnection> CreateDatabaseConnectionAsync(string connectionName, CancellationToken ct = default)
    {
        var conn = await GetByNameAsync(connectionName, ct);
        if (conn == null)
        {
            throw new InvalidOperationException($"Connection '{connectionName}' not found");
        }

        if (!conn.IsActive)
        {
            throw new InvalidOperationException($"Connection '{conn.Name}' is not active");
        }

        try
        {
            return await _databases.CreateAsync(conn.Type, conn.ConnectionString, ct);
        }
        catch (System.Security.Cryptography.CryptographicException ex)
        {
            Log.Error(ex, "Decryption failed for connection '{ConnectionName}'. " +
                         "Possible causes: encryption key mismatch, corrupted connection string, or tampered data.",
                conn.Name);

            throw new InvalidOperationException(
                $"Failed to decrypt connection string for '{conn.Name}'. " +
                "This may indicate a security issue or encryption key mismatch. " +
                "Please verify the REEF_ENCRYPTION_KEY environment variable and connection integrity.",
                ex);
        }
    }

    public Task<(bool Success, string? Message, long ResponseTimeMs)> TestConnectionAsync(
        string type, string connectionString, CancellationToken ct = default) =>
        _brokers.Find(type) is { } broker ? TestBrokerAsync(broker, _brokers.Settings(type, connectionString), ct) : _databases.TestAsync(type, connectionString, ct);

    private static async Task<(bool Success, string? Message, long ResponseTimeMs)> TestBrokerAsync(IMessageBroker broker, string settings, CancellationToken ct)
    {
        var timer = Stopwatch.StartNew();
        try
        {
            await broker.TestAsync(settings, ct);
            return (true, "Connection successful", timer.ElapsedMilliseconds);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            return (false, ex.Message, timer.ElapsedMilliseconds);
        }
    }

    /// <summary>
    /// Update last test result; a test of unsaved changes says nothing about the saved connection and is not stored
    /// </summary>
    public async Task UpdateTestResultAsync(int id, string type, string? tested, bool success, string? message = null, CancellationToken ct = default)
    {
        if (await GetByIdAsync(id, ct) is not { } stored || stored.Type != type)
            return;
        if (!string.IsNullOrEmpty(tested) && _encryptionService.DecryptField(stored.ConnectionString) != _secrets.Pin(_encryptionService.DecryptField(tested)!))
            return;

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(ct);

        const string sql = @"
            UPDATE Connections
            SET LastTestedAt = datetime('now'), LastTestResult = @Result
            WHERE Id = @Id
        ";

        var result = success ? "Success" : $"Failed: {message}";
        await connection.ExecuteAsync(new CommandDefinition(sql, new { Id = id, Result = result }, cancellationToken: ct));
    }
}