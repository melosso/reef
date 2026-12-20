using FluentAssertions;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Reef.Core.Security;
using Reef.Helpers;

namespace Reef.Tests.Security;

public class CorsConfigurationTests
{
    [Theory]
    [InlineData("https://app.example", true)]
    [InlineData("https://APP.example", true)]
    [InlineData("https://evil.example", false)]
    [InlineData("http://app.example", false)]
    [InlineData("https://app.example.evil.example", false)]
    [InlineData("null", false)]
    [InlineData("https://reef.example", true)]
    public void ConfiguredOriginsAndTheOwnAddressAreAllowed(string origin, bool allowed) =>
        AllowedOrigins.Allows(Request("https", "reef.example"), origin, ["https://app.example/"]).Should().Be(allowed);

    [Fact]
    public void PolicyOnlyNamesConfiguredOrigins()
    {
        Policy("https://app.example/", "https://b.example").Origins.Should().Equal("https://app.example", "https://b.example");
        Policy("*").AllowAnyOrigin.Should().BeTrue();
        var none = Policy();
        none.AllowAnyOrigin.Should().BeFalse();
        none.IsOriginAllowed("https://app.example").Should().BeFalse();
    }

    [Theory]
    [InlineData("CORS_ORIGIN")]
    [InlineData("REEF_CORS_ORIGIN")]
    public void CorsOriginReplacesTheDefaultOrigins(string name)
    {
        var defaults = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Reef:AllowedOrigins:0"] = "http://localhost:8085",
            ["Reef:AllowedOrigins:1"] = "http://localhost:3000"
        }).Build();
        var config = new ConfigurationBuilder().AddConfiguration(defaults)
            .AddInMemoryCollection(EnvAliases.Resolve(defaults, new Dictionary<string, string> { [name] = "https://reef.example, https://app.example" })).Build();

        config.GetList("Reef:AllowedOrigins").Should().Equal("https://reef.example", "https://app.example");
    }

    private static CorsPolicy Policy(params string[] origins)
    {
        var builder = new CorsPolicyBuilder();
        AllowedOrigins.Configure(builder, origins);
        return builder.Build();
    }

    private static HttpRequest Request(string scheme, string host)
    {
        var request = new DefaultHttpContext().Request;
        request.Scheme = scheme;
        request.Host = new HostString(host);
        return request;
    }
}
