using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Reef.Core.TemplateEngines;

namespace Reef.Tests.Templates;

public class ScribanFormattingTests
{
    [Theory]
    [InlineData("<!doctype html><html><body>Order</body></html>")]
    [InlineData("<!DOCTYPE html><html><body>Order</body></html>")]
    [InlineData("<html lang=\"en\"><body>Order</body></html>")]
    public async Task HtmlKeepsItsOriginalFormatting(string html)
    {
        var engine = new ScribanTemplateEngine(new ConfigurationBuilder().Build());

        var output = await engine.TransformAsync([new()], html);

        output.Should().Be(html);
    }
}
