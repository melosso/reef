using FluentAssertions;
using Reef.Core.Security;

namespace Reef.Tests.Security;

public class EmailLogMaskTests
{
    [Theory]
    [InlineData("jane.doe@example.com", "j******e@example.com")]
    [InlineData("jo@example.com", "**@example.com")]
    [InlineData("@example.com", "**@example.com")]
    [InlineData("not-an-address", "***@***")]
    [InlineData("a@b@c", "***@***")]
    [InlineData("", "***@***")]
    [InlineData(null, "***@***")]
    public void KeepsTheDomainAndHidesTheName(string? email, string expected) =>
        EmailLogMask.Mask(email).Should().Be(expected);
}
