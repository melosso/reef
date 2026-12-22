using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Dapper;
using Reef.Core.Models;
using Reef.Core.Security;
using Reef.Core.Services;
using Serilog;

namespace Reef.Api;

/// <summary>
/// Single-provider generic OIDC SSO sign-in (Pocket ID, Azure Entra ID, or any standard; discovery-compliant provider). Configuration lives in AdminEndpoints (/api/admin/oidc-settings).
/// </summary>
public static class OidcEndpoints
{
    private const string StateCookie = "reef_oidc_state";

    public static void Map(WebApplication app)
    {
        var group = app.MapGroup("/api/auth/oidc");

        group.MapGet("/status", Status);
        group.MapGet("/start", Start);
        group.MapGet("/callback", Callback);
    }

    /// <summary>
    /// GET /api/auth/oidc/status - Whether SSO is enabled and what to label the login button.; public and cheap; the login page polls this to decide whether to render the button.
    /// </summary>
    private static async Task<IResult> Status([FromServices] AdminService service)
    {
        var settings = await service.GetOidcSettingsAsync();
        return Results.Ok(new
        {
            enabled = settings?.IsEnabled ?? false,
            name = settings?.Name ?? "Single Sign-On"
        });
    }

    /// <summary>
    /// GET /api/auth/oidc/start - Begin the PKCE authorization-code flow and redirect to the IdP.
    /// </summary>
    private static async Task<IResult> Start(
        HttpContext context,
        bool? rememberMe,
        [FromServices] AdminService service)
    {
        var settings = await service.GetOidcSettingsAsync();
        if (settings is not { IsEnabled: true })
            return Results.Redirect("/login?sso=" + OidcFlow.Disabled);

        try
        {
            var redirectUri = RedirectUri(context);
            var start = await OidcFlow.BeginAsync(settings, redirectUri, context.RequestAborted, rememberMe == true);
            context.Response.Cookies.Append(StateCookie, start.State, StateCookieOptions(context));
            return Results.Redirect(start.AuthorizeUrl);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to start the SSO sign-in flow");
            return Results.Redirect("/login?sso=" + OidcFlow.Failed);
        }
    }

    /// <summary>
    /// GET /api/auth/oidc/callback - Complete the flow, resolve the Reef user, and sign them in.
    /// </summary>
    private static async Task<IResult> Callback(
        HttpContext context,
        string? code,
        string? state,
        string? error,
        [FromServices] AdminService service,
        [FromServices] DatabaseConfig dbConfig,
        [FromServices] UserPasswordHasher passwordHasher,
        [FromServices] JwtTokenService jwtService,
        [FromServices] AuditService auditService,
        [FromServices] IHttpClientFactory httpClientFactory,
        [FromServices] NotificationService notificationService,
        [FromServices] LoginThrottle loginThrottle)
    {
        // Another browser must not finish this sign-in
        var ownState = context.Request.Cookies[StateCookie];
        context.Response.Cookies.Delete(StateCookie, StateCookieOptions(context));
        var flow = state == ownState ? OidcFlow.Claim(state) : null;
        if (flow == null) return Results.Redirect("/login?sso=" + OidcFlow.Failed);

        if (!string.IsNullOrEmpty(error) || string.IsNullOrEmpty(code))
        {
            Log.Information("SSO sign-in was cancelled or denied by the provider");
            return Results.Redirect("/login?sso=" + OidcFlow.Denied);
        }

        var pair = await service.GetOidcSettingsForSignInAsync();
        if (pair is not { Settings.IsEnabled: true })
            return Results.Redirect("/login?sso=" + OidcFlow.Disabled);

        var (settings, clientSecret) = pair.Value;

        OidcIdentity? identity;
        try
        {
            using var http = httpClientFactory.CreateClient();
            identity = await OidcFlow.CompleteAsync(settings, clientSecret, flow, code, http, context.RequestAborted);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to complete the SSO sign-in flow");
            identity = null;
        }

        if (identity == null) return Results.Redirect("/login?sso=" + OidcFlow.Failed);

        await using var connection = new SqliteConnection(dbConfig.ConnectionString);
        await connection.OpenAsync();

        var (user, problem) = await ResolveAccountAsync(connection, passwordHasher, settings, identity);
        if (user == null) return Results.Redirect("/login?sso=" + problem);

        if (user.MfaEnabled && !string.IsNullOrEmpty(user.MfaMethod))
        {
            var (sessionId, mfaProblem) = AuthEndpoints.StartMfa(user, context, flow.RememberMe, notificationService, loginThrottle);
            return Results.Redirect(mfaProblem is null ? $"/login?mfa={sessionId}&method={user.MfaMethod}" : "/login?sso=" + OidcFlow.Failed);
        }

        await AuthEndpoints.IssueToken(user, connection, jwtService, auditService, context, flow.RememberMe);
        return Results.Redirect("/workflows");
    }

    /// <summary>
    /// Decide which Reef user an incoming SSO identity maps to: an existing link by subject,; then an auto-link by verified email, then optional first-time provisioning.
    /// </summary>
    internal static async Task<(User? User, string Problem)> ResolveAccountAsync(
        SqliteConnection connection,
        UserPasswordHasher passwordHasher,
        OidcSettings settings,
        OidcIdentity identity)
    {
        var user = await connection.QueryFirstOrDefaultAsync<User>(
            "SELECT * FROM Users WHERE OidcSubject = @Subject AND IsDeleted = 0",
            new { identity.Subject });

        // Links by verified email. The username claim is editable at many providers.
        // Admins assign usernames, users edit their own Email
        if (user == null && identity.EmailVerified && !string.IsNullOrEmpty(identity.Email))
        {
            user = await connection.QueryFirstOrDefaultAsync<User>(
                "SELECT * FROM Users WHERE OidcSubject = '' AND LOWER(Username) = LOWER(@Email) AND IsDeleted = 0",
                new { identity.Email });
        }

        if (user != null)
        {
            await connection.ExecuteAsync(
                "UPDATE Users SET OidcSubject = @Subject WHERE Id = @Id",
                new { identity.Subject, user.Id });
            user.OidcSubject = identity.Subject;
        }
        else if (settings.CreateAccounts)
        {
            var username = await DeriveUniqueUsernameAsync(connection, identity);
            var randomPassword = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24));
            var passwordHash = passwordHasher.HashPassword(randomPassword);

            var userId = await connection.QuerySingleAsync<int>(
                @"INSERT INTO Users (Username, PasswordHash, Role, IsActive, Email, DisplayName, CreatedAt, OidcSubject)
                  VALUES (@Username, @PasswordHash, 'User', 1, @Email, @DisplayName, @CreatedAt, @Subject)
                  RETURNING Id",
                new
                {
                    Username = username,
                    PasswordHash = passwordHash,
                    Email = string.IsNullOrEmpty(identity.Email) ? null : identity.Email,
                    DisplayName = string.IsNullOrEmpty(identity.Username) ? username : identity.Username,
                    CreatedAt = DateTime.UtcNow,
                    identity.Subject
                });

            user = await connection.QueryFirstOrDefaultAsync<User>("SELECT * FROM Users WHERE Id = @Id", new { Id = userId });
        }
        else
        {
            Log.Warning("SSO sign-in for subject {Subject} matched no existing account and account creation is off", identity.Subject);
            return (null, OidcFlow.NoAccount);
        }

        if (user == null || !user.IsActive) return (null, OidcFlow.Disabled);

        return (user, "");
    }

    private static async Task<string> DeriveUniqueUsernameAsync(SqliteConnection connection, OidcIdentity identity)
    {
        var baseName = !string.IsNullOrEmpty(identity.Username) ? identity.Username
            : !string.IsNullOrEmpty(identity.Email) ? identity.Email.Split('@')[0]
            : "user" + identity.Subject;

        baseName = new string(baseName.ToLowerInvariant().Where(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_').ToArray());
        if (string.IsNullOrEmpty(baseName)) baseName = "user";

        var candidate = baseName;
        var suffix = 1;
        while (await connection.ExecuteScalarAsync<int>(
                   "SELECT COUNT(*) FROM Users WHERE LOWER(Username) = @Username", new { Username = candidate }) > 0)
        {
            candidate = $"{baseName}{++suffix}";
        }

        return candidate;
    }

    private static CookieOptions StateCookieOptions(HttpContext context) => new()
    {
        HttpOnly = true,
        Secure = context.Request.IsHttps,
        SameSite = SameSiteMode.Lax,
        MaxAge = OidcFlow.FlowLifetime,
        Path = "/api/auth/oidc"
    };

    private static string RedirectUri(HttpContext context) =>
        $"{context.Request.Scheme}://{context.Request.Host}/api/auth/oidc/callback";
}
