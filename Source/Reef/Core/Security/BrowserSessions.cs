using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using Reef.Core.Models;

namespace Reef.Core.Security;

public sealed class BrowserSessions(IMemoryCache cache, IConfiguration configuration, JwtTokenService tokens)
{
    public const string SessionClaim = "reef_session";
    private const string Cookie = "reef_token";

    public string Start(HttpContext context, User user, bool rememberMe)
    {
        var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var id = SessionId(secret);
        var principal = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(SessionClaim, id),
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Name, user.Username),
            new Claim(ClaimTypes.Role, user.Role),
            new Claim(JwtTokenService.PasswordStampClaim, JwtTokenService.PasswordStamp(user.PasswordHash))
        ], "Browser"));

        var options = new MemoryCacheEntryOptions();
        if (rememberMe)
            options.AbsoluteExpiration = DateTimeOffset.UtcNow.AddDays(configuration.GetValue("Reef:RememberMeDays", 7));
        else
            options.SlidingExpiration = TimeSpan.FromMinutes(tokens.ExpirationMinutes);

        cache.Set(id, principal, options);
        context.Response.Cookies.Append(Cookie, secret, new CookieOptions
        {
            HttpOnly = true,
            Secure = context.Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            Expires = options.AbsoluteExpiration,
            Path = "/"
        });
        return id;
    }

    public ClaimsPrincipal? Read(HttpRequest request) =>
        request.Cookies.TryGetValue(Cookie, out var secret)
            ? cache.Get<ClaimsPrincipal>(SessionId(secret))?.Clone()
            : null;

    public bool IsActive(ClaimsPrincipal principal) =>
        principal.FindFirstValue(SessionClaim) is { } id && cache.TryGetValue(id, out _);

    public void Revoke(HttpContext context)
    {
        if (context.Request.Cookies.TryGetValue(Cookie, out var secret))
            cache.Remove(SessionId(secret));
        if (context.User.FindFirstValue(SessionClaim) is { } id)
            cache.Remove(id);
        context.Response.Cookies.Delete(Cookie, new CookieOptions
        {
            HttpOnly = true,
            Secure = context.Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            Path = "/"
        });
    }

    private static string SessionId(string secret) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));
}
