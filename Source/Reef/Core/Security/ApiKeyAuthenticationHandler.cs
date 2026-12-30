using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace Reef.Core.Security;

public sealed class ApiKeyAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    ApiKeyValidator validator) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "ApiKey";
    public const string Header = "X-Api-Key";
    public const string McpPermissions = """{"mcp":"write"}""";
    private const string WriteClaim = "reef:write";
    private const string McpRunClaim = "reef:mcp-run";
    private const string McpChangeClaim = "reef:mcp-change";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var mcpRequest = Request.Path.StartsWithSegments("/mcp");
        if (!Request.Headers.TryGetValue(Header, out var presented))
        {
            if (!mcpRequest || !System.Net.Http.Headers.AuthenticationHeaderValue.TryParse(Request.Headers.Authorization, out var authorization)
                || !authorization.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase) || authorization.Parameter is null)
                return AuthenticateResult.NoResult();
            presented = authorization.Parameter;
        }

        var key = await validator.ValidateAsync(presented.ToString());
        if (key is null)
            return AuthenticateResult.Fail("Invalid API key");

        var mcp = ApiKeyValidator.CanUseMcp(key.Permissions);
        var write = ApiKeyValidator.CanWrite(key.Permissions);
        if (mcpRequest ? !mcp : mcp && !write)
            return AuthenticateResult.Fail("Key scope does not match endpoint");

        // The User role keeps admin endpoints and privileged settings out of reach
        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.Name, $"apikey:{key.Name}"),
            new Claim("reef:mcp", mcp ? "true" : "false"),
            new Claim(ClaimTypes.Role, "User"),
            new Claim(WriteClaim, write ? "true" : "false"),
            new Claim(McpRunClaim, ApiKeyValidator.CanRunMcp(key.Permissions) ? "true" : "false"),
            new Claim(McpChangeClaim, ApiKeyValidator.CanChangeMcp(key.Permissions) ? "true" : "false")
        ], SchemeName);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }

    public static bool MayWrite(ClaimsPrincipal? user) => user?.HasClaim(WriteClaim, "true") == true;

    public static bool MayRunMcp(ClaimsPrincipal? user) => user?.HasClaim(McpRunClaim, "true") == true;

    public static bool MayChangeMcp(ClaimsPrincipal? user) => user?.HasClaim(McpChangeClaim, "true") == true;

    public static bool MayCall(AuthorizationHandlerContext context) =>
        context.User.Identity?.AuthenticationType != SchemeName
        || MayWrite(context.User)
        || context.Resource is HttpContext http && (HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method));
}
