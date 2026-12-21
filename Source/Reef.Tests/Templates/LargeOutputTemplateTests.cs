using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Reef.Core.TemplateEngines;

namespace Reef.Tests.Templates;

public class LargeOutputTemplateTests
{
    [Fact]
    public async Task TransformAsync_OutputOverOneMegabyte_RendersEveryRow()
    {
        var rows = Enumerable.Range(1, 100).Select(i => new Dictionary<string, object> { ["id"] = i, ["body"] = new string('x', 20_000) }).ToList();

        var html = await new ScribanTemplateEngine(new ConfigurationBuilder().Build())
            .TransformAsync(rows, "{{ for row in rows }}<!doctype html><p>{{ row.body }}</p><b>{{ row.id }}</b>{{ end }}");

        html.Should().EndWith("<b>100</b>");
    }
}
