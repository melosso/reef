using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Reef.Core.Middleware;

namespace Reef.Tests.Security;

public class HstsTests
{
    [Theory]
    [InlineData("Production", true, "https://reef.example", true)]
    [InlineData("Production", true, "http://reef.example", false)]
    [InlineData("Production", true, "https://localhost", false)]
    [InlineData("Production", false, "https://reef.example", false)]
    [InlineData("Development", true, "https://reef.example", false)]
    public async Task HstsRespectsDeploymentAndTransport(string environment, bool enabled, string url, bool expected)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.WebHost.UseTestServer();
        builder.Configuration["Reef:HstsEnabled"] = enabled.ToString();
        await using var app = builder.Build();
        await app.UseSecurityHeadersAsync();
        app.MapGet("/", () => "ok");
        await app.StartAsync(TestContext.Current.CancellationToken);

        using var client = app.GetTestClient();
        using var response = await client.GetAsync(url, TestContext.Current.CancellationToken);

        response.EnsureSuccessStatusCode();
        if (expected)
            response.Headers.GetValues("Strict-Transport-Security").Should().Equal("max-age=2592000");
        else
            response.Headers.Contains("Strict-Transport-Security").Should().BeFalse();
    }
}
