namespace Reef.Core.Security;

/// <summary>
/// Decides which SPA page requests require a signed-in session. Every page except the public ones requires the reef_token cookie.
/// </summary>
public sealed class SpaPageGuard(BrowserSessions sessions, TokenUserValidator users)
{
    // Legacy paths stay public. The SPA rewrites them to /login and /logout.
    private static readonly string[] PublicPages = ["/", "/login", "/logout", "/index", "/logoff", "/forgot-password"];

    public static bool IsPublic(PathString path) =>
        PublicPages.Contains(path.Value?.TrimEnd('/') is { Length: > 0 } trimmed ? trimmed : "/", StringComparer.OrdinalIgnoreCase);

    public async Task<bool> IsSignedInAsync(HttpContext context) =>
        sessions.Read(context.Request) is { } principal && await users.IsCurrentAsync(principal);
}
