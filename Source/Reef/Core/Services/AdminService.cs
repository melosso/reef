using Reef.Core.Database;
// Source/Reef/Core/Services/AdminService.cs
// Service for system administration, metrics, and user management

using Dapper;
using Microsoft.Data.Sqlite;
using Reef.Core.Exceptions;
using Reef.Core.Models;
using Reef.Core.Security;
using Reef.Core.PublicIds;
using Reef.Core.Data;
using Serilog;

namespace Reef.Core.Services;

/// <summary>
/// Service for system administration and monitoring; handles user management, API keys, system metrics, and audit logs
/// </summary>
public class AdminService
{
    private readonly string _connectionString;
    private readonly UserPasswordHasher _userPasswordHasher;
    private readonly EncryptionService _encryptionService;
    private readonly NotificationService _notificationService;
    private readonly PublicIdMap _ids;

    public AdminService(DatabaseConfig config, UserPasswordHasher userPasswordHasher, EncryptionService encryptionService, NotificationService notificationService, PublicIdMap ids)
    {
        _ids = ids;
        _connectionString = config.ConnectionString;
        _userPasswordHasher = userPasswordHasher;
        _encryptionService = encryptionService;
        _notificationService = notificationService;
    }

    /// <summary>
    /// Get system metrics and statistics
    /// </summary>
    public async Task<object> GetSystemMetricsAsync()
    {
        try
        {
            using var conn = new SqliteConnection(_connectionString);
            await conn.OpenAsync();

            // Get total users
            var totalUsers = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM Users");

            // Get total connections
            var totalConnections = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM Connections");

            var totalWorkflows = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM Workflows");
            var activeWorkflows = await conn.ExecuteScalarAsync<int>("""SELECT COUNT(*) FROM Workflows WHERE DocumentJson LIKE '%"active":true%'""");

            var totalExecutions = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM WorkflowExecutions");
            var successfulExecutions = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM WorkflowExecutions WHERE Status = 'Success'");
            var failedLast24h = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM WorkflowExecutions WHERE Status = 'Failed' AND julianday(StartedAt) >= julianday('now', '-1 day')");
            var runningExecutions = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM WorkflowExecutions WHERE Status = 'Running'");
            var successRate = totalExecutions > 0 ? Math.Round((double)successfulExecutions / totalExecutions * 100, 2) : 0;

            // Get total API keys
            var totalApiKeys = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM ApiKeys");

            // Get exports directory size
            long exportsSize = 0;
            var exportsPath = Reef.Helpers.ExportRoot.Path;
            if (Directory.Exists(exportsPath))
            {
                exportsSize = Directory.GetFiles(exportsPath, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
            }

            // Get recent execution statistics
            var recentStats = await conn.QueryFirstOrDefaultAsync<dynamic>(@"SELECT COUNT(*) as Total, SUM(CASE WHEN Status = 'Success' THEN 1 ELSE 0 END) as Success, SUM(CASE WHEN Status = 'Failed' THEN 1 ELSE 0 END) as Failed, AVG(CAST((julianday(CompletedAt) - julianday(StartedAt)) * 86400000 AS INTEGER)) as AvgDurationMs FROM WorkflowExecutions WHERE julianday(StartedAt) >= julianday('now', '-7 days')");

            // Get uptime (from most recent application startup)
            var uptimeQuery = await conn.QueryFirstOrDefaultAsync<DateTime?>("SELECT StartedAt FROM ApplicationStartup ORDER BY StartedAt DESC LIMIT 1");
            var uptime = uptimeQuery.HasValue ? DateTime.UtcNow - uptimeQuery.Value : TimeSpan.Zero;

            // Get database size
            var dbPath = new SqliteConnectionStringBuilder(_connectionString).DataSource;
            long dbSize = 0;
            if (File.Exists(dbPath))
            {
                dbSize = new FileInfo(dbPath).Length;
            }

            // Get notification settings
            var notificationSettings = await conn.QueryFirstOrDefaultAsync<NotificationSettings>("SELECT * FROM NotificationSettings LIMIT 1");
            var notificationsEnabled = notificationSettings?.IsEnabled ?? false;
            var dbSizeThresholdMb = notificationSettings?.DatabaseSizeThresholdBytes ?? 1073741824; // 1 GB default

            // Return a nested object
            return new
            {
                users = totalUsers,
                connections = totalConnections,
                apikeys = totalApiKeys,
                workflows = new
                {
                    total = totalWorkflows,
                    active = activeWorkflows
                },
                executions = new
                {
                    total = totalExecutions,
                    successRate = successRate,
                    failedLast24h = failedLast24h,
                    running = runningExecutions
                },
                system = new
                {
                    databaseSizeMb = Math.Round(dbSize / 1024.0 / 1024.0, 2),
                    databaseSizeThresholdMb = Math.Round(dbSizeThresholdMb / 1024.0 / 1024.0, 2),
                    exportsSizeMb = Math.Round(exportsSize / 1024.0 / 1024.0, 2),
                    uptimeDays = Math.Round(uptime.TotalDays, 2),
                    uptimeHours = (int)uptime.TotalHours
                },
                notifications = new
                {
                    isEnabled = notificationsEnabled,
                    databaseSizeThresholdMb = Math.Round(dbSizeThresholdMb / 1024.0 / 1024.0, 2)
                },
                recentStats = new
                {
                    last7Days = new
                    {
                        total = (int)(recentStats?.Total ?? 0),
                        success = (int)(recentStats?.Success ?? 0),
                        failed = (int)(recentStats?.Failed ?? 0),
                        avgDurationMs = (int)(recentStats?.AvgDurationMs ?? 0)
                    }
                },
                timestamp = DateTime.UtcNow
            };
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error retrieving system metrics");
            throw;
        }
    }

    private static readonly Dictionary<string, string> AuditSortColumns = new()
    {
        ["time"] = "al.Timestamp",
        ["action"] = "al.Action",
        ["entity"] = "(al.EntityType || ' ' || COALESCE(w.Name, ''))",
        ["user"] = "al.PerformedBy",
        ["changes"] = "al.Changes"
    };

    /// <summary>
    /// Get audit logs with optional filtering and pagination
    /// </summary>
    public async Task<(IEnumerable<AuditLogEntry> Logs, int TotalCount, IEnumerable<string> EntityTypes, IEnumerable<string> Actions)> GetAuditLogsAsync(
        int page = 1,
        int pageSize = 50,
        string? entityType = null,
        string? action = null,
        string? username = null,
        DateTime? startDate = null,
        DateTime? endDate = null,
        string? sort = null,
        bool descending = false)
    {
        try
        {
            using var conn = new SqliteConnection(_connectionString);
            await conn.OpenAsync();

            var whereClause = "WHERE 1=1";
            var parameters = new DynamicParameters();

            if (!string.IsNullOrWhiteSpace(entityType))
            {
                whereClause += " AND EntityType = @EntityType";
                parameters.Add("EntityType", entityType);
            }

            if (!string.IsNullOrWhiteSpace(action))
            {
                whereClause += " AND Action = @Action";
                parameters.Add("Action", action);
            }

            if (!string.IsNullOrWhiteSpace(username))
            {
                whereClause += " AND PerformedBy = @Username";
                parameters.Add("Username", username);
            }

            if (startDate.HasValue)
            {
                whereClause += " AND Timestamp >= @StartDate";
                parameters.Add("StartDate", startDate.Value);
            }

            if (endDate.HasValue)
            {
                whereClause += " AND Timestamp <= @EndDate";
                parameters.Add("EndDate", endDate.Value);
            }

            // Get total count
            var countSql = $"SELECT COUNT(*) FROM AuditLog al {whereClause}";
            var totalCount = await conn.ExecuteScalarAsync<int>(countSql, parameters);

            // Get paginated results
            var offset = (page - 1) * pageSize;
            var sql = $@"
                SELECT
                    al.*,
                    NULL AS EntityCode,
                    w.Name AS EntityName
                FROM AuditLog al
                LEFT JOIN Workflows w ON al.EntityType = 'Workflow' AND al.EntityId = w.Id
                {whereClause}
                {SortClause.Build(sort, descending, AuditSortColumns, "al.Timestamp DESC, al.Id DESC")} LIMIT @PageSize OFFSET @Offset";
            parameters.Add("PageSize", pageSize);
            parameters.Add("Offset", offset);

            var logs = await conn.QueryAsync<AuditLogEntry>(sql, parameters);
            var types = await conn.QueryAsync<string>("SELECT DISTINCT EntityType FROM AuditLog ORDER BY EntityType");
            var actions = await conn.QueryAsync<string>("SELECT DISTINCT Action FROM AuditLog ORDER BY Action");
            return (logs, totalCount, types, actions);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error retrieving audit logs");
            throw;
        }
    }

    /// <summary>
    /// Get all users
    /// </summary>
    public async Task<IEnumerable<User>> GetUsersAsync()
    {
        try
        {
            using var conn = new SqliteConnection(_connectionString);
            await conn.OpenAsync();

            // Only return non-deleted users
            var users = await conn.QueryAsync<User>("SELECT * FROM Users WHERE IsDeleted = 0 ORDER BY Username");
            return users;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error retrieving users");
            throw;
        }
    }

    /// <summary>
    /// Create a new user
    /// </summary>
    public async Task<int> CreateUserAsync(string username, string password, string role)
    {
        try
        {
            using var conn = new SqliteConnection(_connectionString);
            await conn.OpenAsync();

            // Normalize username to lowercase for consistency
            var normalizedUsername = username.ToLowerInvariant();

            // Deleted users keep their name
            var exists = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM Users WHERE Username = @Username", new { Username = normalizedUsername });

            if (exists > 0)
            {
                throw new InvalidFieldException("Username", $"Username '{normalizedUsername}' is already taken");
            }

            // Validate role
            if (role != "Admin" && role != "User")
            {
                throw new InvalidOperationException("Role must be 'Admin' or 'User'");
            }

            if (UserPasswordHasher.Problem(password) is { } problem)
                throw new InvalidFieldException("Password", problem);

            // Hash password
            var passwordHash = _userPasswordHasher.HashPassword(password);

            // Insert user with normalized (lowercase) username
            var userId = await conn.QuerySingleAsync<int>(
                @"INSERT INTO Users (Username, PasswordHash, Role, IsActive, CreatedAt, PasswordChangeRequired)
                  VALUES (@Username, @PasswordHash, @Role, 1, @CreatedAt, 0)
                  RETURNING Id",
                new
                {
                    Username = normalizedUsername,
                    PasswordHash = passwordHash,
                    Role = role,
                    CreatedAt = DateTime.UtcNow
                });

            Log.Information("Created user {UserId} with role {Role}", UserLogId.For(_ids, userId), role);

            // Send user creation notification (fire and forget)
            _notificationService.NotifyUserCreationAsync(normalizedUsername, $"{normalizedUsername}@local");

            return userId;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error creating a user");
            throw;
        }
    }

    /// <summary>
    /// Update an existing user with protection for last admin
    /// </summary>
    public async Task<bool> UpdateUserAsync(User user, string? newPassword = null)
    {
        try
        {
            using var conn = new SqliteConnection(_connectionString);
            await conn.OpenAsync();

            // Get the current user state
            var currentUser = await conn.QuerySingleOrDefaultAsync<User>(
                "SELECT * FROM Users WHERE Id = @Id",
                new { user.Id });

            if (currentUser == null)
            {
                throw new InvalidOperationException("User not found");
            }

            // Check if this is the last active administrator
            if ((currentUser.Role == "Admin" || currentUser.Role == "Administrator") && currentUser.IsActive)
            {
                // If trying to disable or change role of admin, check if it's the last one
                if (!user.IsActive || (user.Role != "Admin" && user.Role != "Administrator"))
                {
                    var activeAdminCount = await CountActiveAdministratorsAsync();
                    if (activeAdminCount <= 1)
                    {
                        if (!user.IsActive)
                        {
                            throw new InvalidOperationException("Cannot disable the last active administrator");
                        }
                        if (user.Role != "Admin" && user.Role != "Administrator")
                        {
                            throw new InvalidOperationException("Cannot change role of the last active administrator");
                        }
                    }
                }
            }

            int rowsAffected;

            if (!string.IsNullOrWhiteSpace(newPassword))
            {
                if (UserPasswordHasher.Problem(newPassword) is { } problem)
                    throw new InvalidFieldException("Password", problem);

                // Prevent reusing the same password
                if (_userPasswordHasher.VerifyPassword(newPassword, user.PasswordHash))
                {
                    throw new InvalidFieldException("Password", "New password must be different from the current password");
                }

                // Update with new password
                var passwordHash = _userPasswordHasher.HashPassword(newPassword);
                rowsAffected = await conn.ExecuteAsync(
                    @"UPDATE Users
                      SET Role = @Role, IsActive = @IsActive, DisplayName = @DisplayName, PasswordHash = @PasswordHash
                      WHERE Id = @Id",
                    new
                    {
                        user.Id,
                        user.Role,
                        user.IsActive,
                        user.DisplayName,
                        PasswordHash = passwordHash
                    });

                if (rowsAffected > 0)
                {
                    BootstrapCredentials.Remove(conn.DataSource, user.Username);
                    Log.Information("Updated user {UserId} with new password", user.Id);
                }
            }
            else
            {
                // Update without changing password
                rowsAffected = await conn.ExecuteAsync(
                    @"UPDATE Users
                      SET Role = @Role, IsActive = @IsActive, DisplayName = @DisplayName
                      WHERE Id = @Id",
                    new
                    {
                        user.Id,
                        user.Role,
                        user.IsActive,
                        user.DisplayName
                    });

                if (rowsAffected > 0)
                {
                    Log.Information("Updated user {UserId}", user.Id);
                }
            }

            return rowsAffected > 0;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error updating user {UserId}", user.Id);
            throw;
        }
    }

    /// <summary>
    /// Change username for an existing user with validation, history tracking, and transaction support
    /// </summary>
    public async Task<bool> ChangeUsernameAsync(int userId, string newUsername, string changedBy, int? changedByUserId, string? ipAddress = null)
    {
        try
        {
            using var conn = new SqliteConnection(_connectionString);
            await conn.OpenAsync();

            // Validate username format
            ValidateUsername(newUsername);

            // Normalize new username to lowercase for consistency
            var normalizedUsername = newUsername.ToLowerInvariant().Trim();

            // Start a transaction to ensure atomicity
            using var transaction = conn.BeginTransaction();

            try
            {
                // Get current username before changing
                var currentUsername = await conn.QuerySingleOrDefaultAsync<string>(
                    "SELECT Username FROM Users WHERE Id = @UserId",
                    new { UserId = userId },
                    transaction);

                if (string.IsNullOrEmpty(currentUsername))
                {
                    throw new InvalidOperationException("User not found");
                }

                // Check if username is actually different
                if (currentUsername.Equals(normalizedUsername, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidFieldException("Username", "New username must be different from current username");
                }

                // Check if the new username already exists (case-insensitive), excluding the current user
                var exists = await conn.ExecuteScalarAsync<int>(
                    "SELECT COUNT(*) FROM Users WHERE LOWER(Username) = @Username AND Id != @UserId",
                    new { Username = normalizedUsername, UserId = userId },
                    transaction);

                if (exists > 0)
                {
                    throw new InvalidFieldException("Username", $"Username '{normalizedUsername}' is already taken");
                }

                // Update the username
                var rowsAffected = await conn.ExecuteAsync(
                    "UPDATE Users SET Username = @Username WHERE Id = @Id",
                    new { Username = normalizedUsername, Id = userId },
                    transaction);

                if (rowsAffected == 0)
                {
                    throw new InvalidOperationException("Failed to update username");
                }

                // Record username change in history table
                await conn.ExecuteAsync(
                    @"INSERT INTO UsernameHistory (UserId, OldUsername, NewUsername, ChangedAt, ChangedBy, ChangedByUserId, IpAddress)
                      VALUES (@UserId, @OldUsername, @NewUsername, @ChangedAt, @ChangedBy, @ChangedByUserId, @IpAddress)",
                    new
                    {
                        UserId = userId,
                        OldUsername = currentUsername,
                        NewUsername = normalizedUsername,
                        ChangedAt = DateTime.UtcNow,
                        ChangedBy = changedBy,
                        ChangedByUserId = changedByUserId,
                        IpAddress = ipAddress
                    },
                    transaction);

                // Note: CreatedBy columns now store User IDs (integers), not usernames
                // No backfill needed - the User ID reference remains valid after username change

                // Commit the transaction
                transaction.Commit();

                Log.Information("Changed the username of user {UserId}", UserLogId.For(_ids, userId));

                return true;
            }
            catch
            {
                transaction.Rollback();
                throw;
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error changing username for user {UserId}", UserLogId.For(_ids, userId));
            throw;
        }
    }

    /// <summary>
    /// Validate username format and requirements
    /// </summary>
    public static void ValidateUsername(string username)
    {
        if (string.IsNullOrWhiteSpace(username))
        {
            throw new InvalidFieldException("Username", "Username cannot be empty");
        }

        var trimmedUsername = username.Trim();

        // Check length
        if (trimmedUsername.Length < 3)
        {
            throw new InvalidFieldException("Username", "Username must be at least 3 characters long");
        }

        if (trimmedUsername.Length > 50)
        {
            throw new InvalidFieldException("Username", "Username cannot exceed 50 characters");
        }

        // Check format: allow alphanumeric, underscores, hyphens, dots, @ symbol (for email addresses)
        if (!System.Text.RegularExpressions.Regex.IsMatch(trimmedUsername, @"^[a-zA-Z0-9._@-]+$"))
        {
            throw new InvalidFieldException("Username", "Username can only contain letters, numbers, underscores, hyphens, dots, and @ symbols");
        }

        // If contains @, validate as email format
        if (trimmedUsername.Contains("@"))
        {
            // Basic email validation
            var emailRegex = new System.Text.RegularExpressions.Regex(@"^[a-zA-Z0-9._-]+@[a-zA-Z0-9.-]+\.[a-zA-Z]{2,}$");
            if (!emailRegex.IsMatch(trimmedUsername))
            {
                throw new InvalidFieldException("Username", "Invalid email address format");
            }
        }
        else
        {
            // For non-email usernames, apply the original rules
            // Cannot start or end with dots, underscores, or hyphens
            if (System.Text.RegularExpressions.Regex.IsMatch(trimmedUsername, @"^[._-]|[._-]$"))
            {
                throw new InvalidFieldException("Username", "Username cannot start or end with dots, underscores, or hyphens");
            }

            // Cannot have consecutive dots
            if (trimmedUsername.Contains(".."))
            {
                throw new InvalidFieldException("Username", "Username cannot contain consecutive dots");
            }
        }
    }

    /// <summary>
    /// Count active administrators (for last admin protection)
    /// </summary>
    public async Task<int> CountActiveAdministratorsAsync()
    {
        try
        {
            using var conn = new SqliteConnection(_connectionString);
            await conn.OpenAsync();

            var count = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM Users WHERE (Role = 'Admin' OR Role = 'Administrator') AND IsActive = 1");

            return count;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error counting active administrators");
            throw;
        }
    }

    /// <summary>
    /// Delete a user
    /// </summary>
    public async Task<bool> DeleteUserAsync(int userId, string deletedBy = "System")
    {
        try
        {
            using var conn = new SqliteConnection(_connectionString);
            await conn.OpenAsync();

            // Soft delete: set IsDeleted flag instead of actually deleting
            var rowsAffected = await conn.ExecuteAsync(
                @"UPDATE Users 
                  SET IsDeleted = 1, 
                      DeletedAt = @DeletedAt, 
                      DeletedBy = @DeletedBy,
                      IsActive = 0
                  WHERE Id = @Id AND IsDeleted = 0",
                new
                {
                    Id = userId,
                    DeletedAt = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss"),
                    DeletedBy = deletedBy
                });

            if (rowsAffected > 0)
            {
                Log.Information("Soft deleted user {UserId}", UserLogId.For(_ids, userId));
            }

            return rowsAffected > 0;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error soft deleting user {UserId}", userId);
            throw;
        }
    }

    /// <summary>
    /// Get all API keys
    /// </summary>
    public async Task<IEnumerable<ApiKey>> GetApiKeysAsync()
    {
        try
        {
            using var conn = new SqliteConnection(_connectionString);
            await conn.OpenAsync();

            var keys = await conn.QueryAsync<ApiKey>(
                "SELECT * FROM ApiKeys ORDER BY CreatedAt DESC");

            return keys;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error retrieving API keys");
            throw;
        }
    }

    /// <summary>
    /// Create a new API key; returns tuple of (keyId, apiKeyValue)
    /// </summary>
    public async Task<(int KeyId, string ApiKeyValue)> CreateApiKeyAsync(
        string name,
        string permissions,
        DateTime? expiresAt = null)
    {
        try
        {
            using var conn = new SqliteConnection(_connectionString);
            await conn.OpenAsync();

            var (apiKeyValue, keyPrefix, keyHash) = ApiKeyValidator.Generate();

            // Insert API key
            var keyId = await conn.QuerySingleOrDefaultAsync<int?>(
                @"INSERT INTO ApiKeys (Name, KeyPrefix, KeyHash, Permissions, ExpiresAt, IsActive, CreatedAt) 
                  SELECT @Name, @KeyPrefix, @KeyHash, @Permissions, @ExpiresAt, 1, @CreatedAt
                  WHERE NOT EXISTS (SELECT 1 FROM ApiKeys WHERE Name = @Name)
                  RETURNING Id",
                new
                {
                    Name = name,
                    KeyPrefix = keyPrefix,
                    KeyHash = keyHash,
                    Permissions = permissions,
                    ExpiresAt = expiresAt,
                    CreatedAt = DateTime.UtcNow
                }) ?? throw new DuplicateNameException($"API key '{name}' already exists. Choose another name.");

            Log.Information("Created API key {Name} (ID: {KeyId})", name, keyId);

            // Send API key creation notification (fire and forget)
            _notificationService.NotifyApiKeyCreationAsync(name);

            return (keyId, apiKeyValue);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error creating API key {Name}", name);
            throw;
        }
    }

    /// <summary>
    /// Replace the secret of an API key, returns null when the key does not exist
    /// </summary>
    public async Task<string?> RotateApiKeyAsync(int keyId)
    {
        await using var conn = new SqliteConnection(_connectionString);
        var key = await conn.QuerySingleOrDefaultAsync<ApiKey>("SELECT * FROM ApiKeys WHERE Id = @keyId", new { keyId });
        if (key is null)
            return null;
        if (key.ExpiresAt < DateTime.UtcNow)
            throw new InvalidOperationException("This API key has expired. Create a new key.");

        var (apiKeyValue, keyPrefix, keyHash) = ApiKeyValidator.Generate();
        var rows = await conn.ExecuteAsync(
            "UPDATE ApiKeys SET KeyPrefix = @keyPrefix, KeyHash = @keyHash, CreatedAt = @now, LastUsedAt = NULL WHERE Id = @keyId",
            new { keyId, keyPrefix, keyHash, now = DateTime.UtcNow });
        if (rows == 0)
            return null;

        Log.Information("Rotated API key {KeyId}", keyId);
        return apiKeyValue;
    }

    /// <summary>
    /// Change the MCP access of a key that already has MCP access
    /// </summary>
    public async Task<bool> SetMcpLevelAsync(int keyId, string level)
    {
        await using var conn = new SqliteConnection(_connectionString);
        return await conn.ExecuteAsync("""
            UPDATE ApiKeys SET Permissions = json_set(Permissions, '$.mcp', @level)
            WHERE Id = @keyId AND json_extract(Permissions, '$.mcp') IN (1, 'read', 'run', 'change', 'write')
            """, new { keyId, level }) > 0;
    }

    /// <summary>
    /// Revoke (delete) an API key
    /// </summary>
    public async Task<bool> RevokeApiKeyAsync(int keyId)
    {
        try
        {
            using var conn = new SqliteConnection(_connectionString);
            await conn.OpenAsync();

            var rowsAffected = await conn.ExecuteAsync(
                "DELETE FROM ApiKeys WHERE Id = @Id",
                new { Id = keyId });

            if (rowsAffected > 0)
            {
                Log.Information("Revoked API key {KeyId}", keyId);
            }

            return rowsAffected > 0;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error revoking API key {KeyId}", keyId);
            throw;
        }
    }


    /// <summary>
    /// Generate a random confirmation string for dangerous operations; format: word_word_word (e.g., donald_duck_carrot)
    /// </summary>
    public string GenerateConfirmationString()
    {
        var words = new[]
        {
            "apple", "banana", "carrot", "dragon", "elephant", "falcon", "giraffe", "hammer",
            "igloo", "jacket", "kangaroo", "lemon", "mango", "needle", "orange", "penguin",
            "quartz", "rabbit", "sandwich", "turtle", "umbrella", "violet", "walrus", "xylophone",
            "yellow", "zebra", "anchor", "bridge", "castle", "diamond", "eclipse", "forest",
            "sinister", "vecna", "whitestone", "bridge", "flayer", "wheeler", "stranger", "billy",
            "galaxy", "horizon", "island", "jungle", "knight", "lantern", "mountain", "nebula",
            "ocean", "palace", "quantum", "river", "sunset", "thunder", "universe", "volcano",
            "whisper", "crystal", "meadow", "phoenix", "shadow", "starlight", "waterfall"
        };

        var random = new Random();
        var word1 = words[random.Next(words.Length)];
        var word2 = words[random.Next(words.Length)];
        var word3 = words[random.Next(words.Length)];

        return $"{word1}_{word2}_{word3}";
    }

    /// <summary>
    /// Reset the database completely; deletes the database file and recreates it with initial data
    /// </summary>
    public async Task<bool> ResetDatabaseAsync()
    {
        try
        {
            var dbPath = new SqliteConnectionStringBuilder(_connectionString).DataSource;

            if (string.IsNullOrEmpty(dbPath) || !File.Exists(dbPath))
            {
                Log.Warning("Database file not found at {DbPath}", dbPath);
                return false;
            }

            Log.Warning("DANGER: Resetting database at {DbPath}", dbPath);

            // Close any existing connections
            SqliteConnection.ClearAllPools();

            // Delete the database file
            File.Delete(dbPath);
            // An old write log would put old pages in the new file
            File.Delete(dbPath + "-wal");
            File.Delete(dbPath + "-shm");
            Log.Information("Database file deleted successfully");

            // Recreate the database
            var dbInitializer = new DatabaseInitializer(_connectionString, _encryptionService);
            await dbInitializer.PrepareAsync();

            Log.Information("Database reset and reseeded successfully");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error resetting database");
            throw;
        }
    }

    /// <summary>
    /// Clear audit logs older than specified days; minimum retention period is 90 days
    /// </summary>
    public async Task<int> ClearOldAuditLogsAsync(int retentionDays)
    {
        try
        {
            if (retentionDays < 90)
            {
                throw new InvalidOperationException("Cannot delete audit logs newer than 90 days. Minimum retention is 90 days.");
            }

            using var conn = new SqliteConnection(_connectionString);
            await conn.OpenAsync();

            var cutoffDate = DateTime.UtcNow.AddDays(-retentionDays);
            var deletedCount = await conn.ExecuteAsync(
                "DELETE FROM AuditLog WHERE Timestamp < @CutoffDate",
                new { CutoffDate = cutoffDate });

            Log.Information("Deleted {Count} audit log entries older than {Days} days", deletedCount, retentionDays);
            return deletedCount;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error clearing old audit logs");
            throw;
        }
    }

    /// <summary>
    /// Clear execution logs older than specified days
    /// </summary>
    public async Task<int> ClearOldExecutionLogsAsync(int retentionDays)
    {
        try
        {
            if (retentionDays < 1)
            {
                throw new InvalidOperationException("Retention days must be at least 1");
            }

            using var conn = new SqliteConnection(_connectionString);
            await conn.OpenAsync();

            var cutoffDate = DateTime.UtcNow.AddDays(-retentionDays);
            var old = new { CutoffDate = cutoffDate.ToString("O") };
            await conn.ExecuteAsync("DELETE FROM NodeRuns WHERE WorkflowExecutionId IN (SELECT Id FROM WorkflowExecutions WHERE StartedAt < @CutoffDate AND Status NOT IN ('Running', 'Waiting', 'Queued') AND Id NOT IN (SELECT WorkflowExecutionId FROM PendingEmailApprovals WHERE WorkflowExecutionId IS NOT NULL))", old);
            var deletedCount = await conn.ExecuteAsync("DELETE FROM WorkflowExecutions WHERE StartedAt < @CutoffDate AND Status NOT IN ('Running', 'Waiting', 'Queued') AND Id NOT IN (SELECT WorkflowExecutionId FROM PendingEmailApprovals WHERE WorkflowExecutionId IS NOT NULL)", old);

            Log.Information("Deleted {Count} execution log entries older than {Days} days", deletedCount, retentionDays);
            return deletedCount;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error clearing old execution logs");
            throw;
        }
    }

    /// <summary>
    /// Clear all execution logs
    /// </summary>
    public async Task<int> ClearAllExecutionLogsAsync()
    {
        try
        {
            using var conn = new SqliteConnection(_connectionString);
            await conn.OpenAsync();

            // First get the count
            var totalCount = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM WorkflowExecutions WHERE Status NOT IN ('Running', 'Queued')");
            await conn.ExecuteAsync("DELETE FROM NodeRuns WHERE WorkflowExecutionId IN (SELECT Id FROM WorkflowExecutions WHERE Status NOT IN ('Running', 'Queued')); DELETE FROM PendingEmailApprovals WHERE WorkflowExecutionId IN (SELECT Id FROM WorkflowExecutions WHERE Status NOT IN ('Running', 'Queued')); DELETE FROM WorkflowExecutions WHERE Status NOT IN ('Running', 'Queued')");

            Log.Warning("DANGER: Deleted ALL execution logs ({Count} entries)", totalCount);
            return totalCount;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error clearing all execution logs");
            throw;
        }
    }

    /// <summary>
    /// Get system notification settings
    /// </summary>
    public async Task<NotificationSettings?> GetNotificationSettingsAsync()
    {
        try
        {
            using var conn = new SqliteConnection(_connectionString);
            await conn.OpenAsync();

            const string sql = "SELECT * FROM NotificationSettings LIMIT 1";
            var result = await conn.QueryFirstOrDefaultAsync<NotificationSettings>(sql);
            return result;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error retrieving notification settings");
            return null;
        }
    }

    /// <summary>
    /// Update system notification settings; creates new settings if none exist
    /// </summary>
    public async Task<bool> UpdateNotificationSettingsAsync(NotificationSettings settings)
    {
        try
        {
            using var conn = new SqliteConnection(_connectionString);
            await conn.OpenAsync();

            // Check if settings exist
            const string checkSql = "SELECT COUNT(*) FROM NotificationSettings";
            var count = await conn.ExecuteScalarAsync<int>(checkSql);

            // Compute hash for tamper detection
            settings.Hash = Reef.Helpers.HashHelper.ComputeDestinationHash(
                settings.Id.ToString(),
                settings.DestinationId.ToString(),
                System.Text.Json.JsonSerializer.Serialize(settings));

            settings.UpdatedAt = DateTime.UtcNow;

            if (count > 0)
            {
                // Update existing
                const string updateSql = @"
                    UPDATE NotificationSettings SET
                        IsEnabled = @IsEnabled,
                        DestinationId = @DestinationId,
                        DestinationName = @DestinationName,
                        NotifyOnJobFailure = @NotifyOnJobFailure,
                        NotifyOnJobSuccess = @NotifyOnJobSuccess,
                        NotifyOnProfileFailure = @NotifyOnProfileFailure,
                        NotifyOnProfileSuccess = @NotifyOnProfileSuccess,
                        NotifyOnImportProfileFailure = @NotifyOnImportProfileFailure,
                        NotifyOnImportProfileSuccess = @NotifyOnImportProfileSuccess,
                        NotifyOnDatabaseSizeThreshold = @NotifyOnDatabaseSizeThreshold,
                        DatabaseSizeThresholdBytes = @DatabaseSizeThresholdBytes,
                        NotifyOnNewUser = @NotifyOnNewUser,
                        NotifyOnNewApiKey = @NotifyOnNewApiKey,
                        NotifyOnNewWebhook = @NotifyOnNewWebhook,
                        NotifyOnNewEmailApproval = @NotifyOnNewEmailApproval,
                        NewEmailApprovalCooldownHours = @NewEmailApprovalCooldownHours,
                        EnableCTA = @EnableCTA,
                        CTAUrl = @CTAUrl,
                        RecipientEmails = @RecipientEmails,
                        UpdatedAt = @UpdatedAt,
                        Hash = @Hash
                    WHERE Id = (SELECT Id FROM NotificationSettings LIMIT 1)";

                await conn.ExecuteAsync(updateSql, settings);
            }
            else
            {
                // Insert new
                const string insertSql = @"
                    INSERT INTO NotificationSettings (
                        IsEnabled, DestinationId, DestinationName,
                        NotifyOnJobFailure, NotifyOnJobSuccess,
                        NotifyOnProfileFailure, NotifyOnProfileSuccess,
                        NotifyOnImportProfileFailure, NotifyOnImportProfileSuccess,
                        NotifyOnDatabaseSizeThreshold, DatabaseSizeThresholdBytes,
                        NotifyOnNewUser, NotifyOnNewApiKey, NotifyOnNewWebhook,
                        NotifyOnNewEmailApproval, NewEmailApprovalCooldownHours,
                        EnableCTA, CTAUrl,
                        RecipientEmails, CreatedAt, UpdatedAt, Hash)
                    VALUES (
                        @IsEnabled, @DestinationId, @DestinationName,
                        @NotifyOnJobFailure, @NotifyOnJobSuccess,
                        @NotifyOnProfileFailure, @NotifyOnProfileSuccess,
                        @NotifyOnImportProfileFailure, @NotifyOnImportProfileSuccess,
                        @NotifyOnDatabaseSizeThreshold, @DatabaseSizeThresholdBytes,
                        @NotifyOnNewUser, @NotifyOnNewApiKey, @NotifyOnNewWebhook,
                        @NotifyOnNewEmailApproval, @NewEmailApprovalCooldownHours,
                        @EnableCTA, @CTAUrl,
                        @RecipientEmails, @CreatedAt, @UpdatedAt, @Hash)";

                await conn.ExecuteAsync(insertSql, settings);
            }

            Log.Information("Updated notification settings");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error updating notification settings");
            return false;
        }
    }

    /// <summary>
    /// Get the single-provider OIDC SSO configuration. Never returns the decrypted client secret.
    /// </summary>
    public async Task<OidcSettings?> GetOidcSettingsAsync()
    {
        using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync();
        return await conn.QueryFirstOrDefaultAsync<OidcSettings>("SELECT * FROM OidcSettings LIMIT 1");
    }

    /// <summary>
    /// Get the OIDC settings with the client secret decrypted, for use by the sign-in flow only.
    /// </summary>
    public async Task<(OidcSettings Settings, string? ClientSecret)?> GetOidcSettingsForSignInAsync()
    {
        var settings = await GetOidcSettingsAsync();
        if (settings == null) return null;
        var secret = _encryptionService.DecryptField(settings.ClientSecretEncrypted);
        return (settings, secret);
    }

    /// <summary>
    /// Update the single-provider OIDC SSO configuration. Leaves the stored client secret untouched; when <paramref name="newClientSecret"/> is null (the admin UI never echoes the secret back).
    /// </summary>
    public async Task<bool> UpdateOidcSettingsAsync(OidcSettings settings, string? newClientSecret)
    {
        try
        {
            using var conn = new SqliteConnection(_connectionString);
            await conn.OpenAsync();

            var existing = await conn.QueryFirstOrDefaultAsync<OidcSettings>("SELECT * FROM OidcSettings LIMIT 1");
            settings.ClientSecretEncrypted = newClientSecret != null
                ? _encryptionService.Encrypt(newClientSecret)
                : existing?.ClientSecretEncrypted;
            settings.UpdatedAt = DateTime.UtcNow;

            if (existing != null)
            {
                const string updateSql = @"
                    UPDATE OidcSettings SET
                        IsEnabled = @IsEnabled,
                        Name = @Name,
                        Authority = @Authority,
                        ClientId = @ClientId,
                        ClientSecretEncrypted = @ClientSecretEncrypted,
                        Scopes = @Scopes,
                        UsernameClaim = @UsernameClaim,
                        EmailClaim = @EmailClaim,
                        CreateAccounts = @CreateAccounts,
                        UpdatedAt = @UpdatedAt
                    WHERE Id = (SELECT Id FROM OidcSettings LIMIT 1)";
                await conn.ExecuteAsync(updateSql, settings);
            }
            else
            {
                const string insertSql = @"
                    INSERT INTO OidcSettings (
                        IsEnabled, Name, Authority, ClientId, ClientSecretEncrypted,
                        Scopes, UsernameClaim, EmailClaim, CreateAccounts, UpdatedAt)
                    VALUES (
                        @IsEnabled, @Name, @Authority, @ClientId, @ClientSecretEncrypted,
                        @Scopes, @UsernameClaim, @EmailClaim, @CreateAccounts, @UpdatedAt)";
                await conn.ExecuteAsync(insertSql, settings);
            }

            Log.Information("Updated OIDC SSO settings");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error updating OIDC SSO settings");
            return false;
        }
    }
}