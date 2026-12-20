using Microsoft.AspNetCore.Cors.Infrastructure;

namespace Reef.Core.Security;

public static class AllowedOrigins
{
    public const string Key = "Reef:AllowedOrigins";

    // Reef serves the web ui itself, so its own address needs no configuration
    public static bool Allows(HttpRequest request, string origin, string[] configured) =>
        string.Equals(origin, $"{request.Scheme}://{request.Host}", StringComparison.OrdinalIgnoreCase)
        || configured.Contains("*")
        || Trimmed(configured).Contains(origin, StringComparer.OrdinalIgnoreCase);

    public static void Configure(CorsPolicyBuilder policy, string[] configured)
    {
        if (configured.Contains("*"))
            policy.AllowAnyOrigin();
        else
            policy.WithOrigins(Trimmed(configured));
        policy.AllowAnyMethod().AllowAnyHeader();
    }

    // Browsers send an origin without a trailing slash
    private static string[] Trimmed(string[] origins) => [.. origins.Select(o => o.TrimEnd('/'))];
}
