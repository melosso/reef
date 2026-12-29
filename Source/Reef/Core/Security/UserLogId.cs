using System.Security.Claims;
using Reef.Core.PublicIds;

namespace Reef.Core.Security;

/// <summary>Names a user in log text by the public Users id, so usernames and email addresses stay out of the logs</summary>
public static class UserLogId
{
    public static string For(PublicIdMap? ids, long userId) => ids?.ToUlid("Users", userId) ?? $"#{userId}";

    public static string For(HttpContext context, long userId) => For(context.RequestServices.GetService<PublicIdMap>(), userId);

    public static string For(HttpContext context) =>
        long.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? For(context, id)
        : context.User.Identity?.Name is { } name && name.StartsWith("apikey:", StringComparison.Ordinal) ? name
        : "anonymous";
}
