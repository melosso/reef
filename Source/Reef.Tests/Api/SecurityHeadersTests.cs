using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class SecurityHeadersTests(ReefApiFactory factory)
{
    [Theory]
    [InlineData("/login", 200)]
    [InlineData("/app/icon.svg", 200)]
    [InlineData("/api/auth/oidc/status", 200)]
    [InlineData("/api/does-not-exist", 404)]
    [InlineData("/account", 302)]
    public async Task BrowserPoliciesCoverPagesAssetsAndApiResponses(string path, int status)
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        ((int)response.StatusCode).Should().Be(status);
        var headers = response.Headers;
        headers.GetValues("Content-Security-Policy").Single().Should()
            .Contain("img-src 'self' data:;").And.Contain("base-uri 'none'").And.Contain("script-src 'self' 'sha256-");
        headers.GetValues("X-Content-Type-Options").Should().Equal("nosniff");
        headers.GetValues("X-Frame-Options").Should().Equal("DENY");
        headers.GetValues("X-XSS-Protection").Should().Equal("0");
        headers.GetValues("Referrer-Policy").Should().Equal("strict-origin-when-cross-origin");
        headers.GetValues("Permissions-Policy").Should().Equal("geolocation=(), camera=(), microphone=(), payment=()");
        headers.GetValues("Cross-Origin-Opener-Policy").Should().Equal("same-origin");
        headers.GetValues("Cross-Origin-Resource-Policy").Should().Equal("same-origin");
        headers.GetValues("Origin-Agent-Cluster").Should().Equal("?1");
        headers.Contains("Strict-Transport-Security").Should().BeFalse();
    }
}
