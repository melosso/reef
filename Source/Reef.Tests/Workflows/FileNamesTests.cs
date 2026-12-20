using FluentAssertions;
using Reef.Core.Workflows.Engine;
using Xunit;

namespace Reef.Tests.Workflows;

public class FileNamesTests
{
    [Fact]
    public void DefaultNameIsReadableAndUnique()
    {
        var names = Enumerable.Range(0, 20).Select(_ => FileNames.Generate("", "Orders: daily / NL", "csv")).ToList();

        names.Should().OnlyHaveUniqueItems().And.AllSatisfy(n => n.Should().MatchRegex(@"^Orders_daily_NL_\d{8}_\d{6}_[0-9a-f]{8}\.csv$"));
    }
}
