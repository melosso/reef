using Reef.Core.Security;

namespace Reef.Core.Middleware;

public static class SecurityHeadersExtensions
{
    public static async Task UseSecurityHeadersAsync(this WebApplication app)
    {
        if (!app.Environment.IsDevelopment() && app.Configuration.GetValue("Reef:HstsEnabled", true))
            app.UseHsts();

        var shell = app.Environment.WebRootFileProvider.GetFileInfo("app/index.html");
        using var reader = shell.Exists ? new StreamReader(shell.CreateReadStream()) : null;
        var policy = ContentSecurityPolicy.Build(reader is null ? null : await reader.ReadToEndAsync());

        app.Use((HttpContext context, RequestDelegate next) =>
        {
            var headers = context.Response.Headers;
            headers.ContentSecurityPolicy = policy;
            headers.XContentTypeOptions = "nosniff";
            headers.XFrameOptions = "DENY";
            headers["X-XSS-Protection"] = "0";
            headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
            headers["Permissions-Policy"] = "geolocation=(), camera=(), microphone=(), payment=()";
            headers["Cross-Origin-Opener-Policy"] = "same-origin";
            headers["Cross-Origin-Resource-Policy"] = "same-origin";
            headers["Origin-Agent-Cluster"] = "?1";
            return next(context);
        });
    }
}
