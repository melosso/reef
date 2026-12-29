using System.Security.Claims;
using Dapper;
using Microsoft.Data.Sqlite;
using Reef.Core.Models;

namespace Reef.Core.Security;

/// <summary>
/// Rejects tokens of deactivated or deleted accounts and of accounts with a different role or password.
/// </summary>
public sealed class TokenUserValidator(Reef.DatabaseConfig config, BrowserSessions sessions)
{
    public async Task<bool> IsCurrentAsync(ClaimsPrincipal principal) => await FindCurrentAsync(principal) is not null;

    public async Task<User?> FindCurrentAsync(ClaimsPrincipal principal)
    {
        if (!sessions.IsActive(principal)) return null;
        if (!int.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier) ?? principal.FindFirstValue("userId"), out var id))
            return null;

        await using var connection = new SqliteConnection(config.ConnectionString);
        var user = await connection.QuerySingleOrDefaultAsync<User>("SELECT * FROM Users WHERE Id = @id", new { id });
        return user is { IsActive: true, IsDeleted: false }
            && user.Role == principal.FindFirstValue(ClaimTypes.Role)
            && JwtTokenService.PasswordStamp(user.PasswordHash) == principal.FindFirstValue(JwtTokenService.PasswordStampClaim) ? user : null;
    }
}
