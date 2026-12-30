using FluentAssertions;
using Reef.Core.Workflows.Engine;

namespace Reef.Tests.Workflows;

public class RowValuesTests
{
    [Fact]
    public void DatesBecomeIsoText()
    {
        RowValues.Text(new DateTime(2026, 12, 21, 10, 0, 0, DateTimeKind.Utc)).Should().Be("2026-12-21T10:00:00.0000000Z");
        RowValues.Text(new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.FromHours(1))).Should().Be("2026-12-21T10:00:00.0000000+01:00");
        RowValues.Text(new DateOnly(2026, 12, 21)).Should().Be("2026-12-21");
    }

    [Theory(DisplayName = "Paths read nested values and keys with dots")]
    [InlineData("list.0.name", "plain")]
    [InlineData("list.0.a.b", "dotted")]
    [InlineData("list.0.a.b.c", "deep")]
    [InlineData("list.1.name", null)]
    [InlineData("list.0.name.x", null)]
    public void ReadsPaths(string path, string? expected)
    {
        var item = new Dictionary<string, object?> { ["name"] = "plain", ["a.b"] = "dotted", ["a"] = new Dictionary<string, object?> { ["b.c"] = "deep" } };
        RowValues.Get(new() { ["list"] = new List<object?> { item } }, path).Should().Be(expected);
    }
}
