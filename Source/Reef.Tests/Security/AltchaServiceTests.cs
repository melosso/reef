using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Reef.Core.Models;
using Reef.Core.Security;

namespace Reef.Tests.Security;

public class AltchaServiceTests
{
    private static AltchaService Service(string environment = "Production") => new(
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Reef:Jwt:SecretKey"] = "altcha-test-secret-0123456789abcdef" }).Build(),
        new HostingEnvironment { EnvironmentName = environment });

    private static string Solve(AltchaChallenge challenge, int? number = null)
    {
        number ??= Enumerable.Range(0, challenge.Maxnumber + 1)
            .First(n => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(challenge.Salt + n))) == challenge.Challenge);
        var json = JsonSerializer.Serialize(new { algorithm = challenge.Algorithm, challenge = challenge.Challenge, number, salt = challenge.Salt, signature = challenge.Signature });
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
    }

    [Fact]
    public void SolvedChallengePassesOnce()
    {
        var service = Service();
        var payload = Solve(service.CreateChallenge());

        service.Verify(payload).Should().BeTrue();
        service.Verify(payload).Should().BeFalse();
    }

    [Fact]
    public void WrongNumberOrForeignSignatureFails()
    {
        var service = Service();
        var challenge = service.CreateChallenge();

        service.Verify(Solve(challenge, number: -1)).Should().BeFalse();
        Service().Verify(Solve(challenge with { Signature = new string('0', 64) })).Should().BeFalse();
        service.Verify("not base64 {").Should().BeFalse();
        service.Verify(null).Should().BeFalse();
    }

    [Fact]
    public void DevelopmentAcceptsAnyPayloadSoLocalAgentsCanSignIn() =>
        Service(Environments.Development).Verify(null).Should().BeTrue();

    [Theory]
    [InlineData("https", "reef.example.com", true)]
    [InlineData("http", "localhost:8085", true)]
    [InlineData("http", "app.localhost", true)]
    [InlineData("http", "127.0.0.1:8085", true)]
    [InlineData("http", "[::1]:8085", true)]
    [InlineData("http", "192.168.1.20:8085", false)]
    [InlineData("http", "reef.example.com", false)]
    public void AppliesOnlyWhereBrowsersCanSolveIt(string scheme, string host, bool expected)
    {
        var request = new DefaultHttpContext().Request;
        request.Scheme = scheme;
        request.Host = new HostString(host);
        AltchaService.Applies(request).Should().Be(expected);
    }
}
