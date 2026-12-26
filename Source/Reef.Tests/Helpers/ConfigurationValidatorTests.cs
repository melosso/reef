using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Reef.Core.Services;

namespace Reef.Tests.Helpers;

public class ConfigurationValidatorTests
{
    [Fact]
    public void ValidateConfiguration_WithoutSettings_NamesTheEnvironmentVariables()
    {
        var validate = () => ConfigurationValidator.ValidateConfiguration(new ConfigurationBuilder().Build());

        validate.Should().Throw<InvalidOperationException>().Which.Message.Should()
            .ContainAll("DATABASE_PATH", "JWT_SECRET_KEY", "JWT_ISSUER", "JWT_AUDIENCE", "LISTEN_PORT").And.NotContain("Reef:");
    }
}
