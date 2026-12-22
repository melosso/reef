using System.Security.Claims;
using Reef.Core.Services;

namespace Reef.Api;

public static class InboxEndpoints
{
    public static void Map(WebApplication app) =>
        app.MapGet("/api/inbox", (InboxService inbox, HttpContext context, CancellationToken ct, string tab = "pending", int page = 1, int pageSize = 25) =>
            inbox.ListAsync(tab, page, pageSize is 25 or 50 or 100 ? pageSize : 25, context.User.FindFirstValue(ClaimTypes.Role), ct)).RequireAuthorization();
}
