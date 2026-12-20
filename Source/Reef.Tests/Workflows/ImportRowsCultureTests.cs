using System.Globalization;
using FluentAssertions;
using Reef.Core.Services;

namespace Reef.Tests.Workflows;

public class ImportRowsCultureTests
{
    [Fact]
    public void DecimalsKeepTheirValueOnAServerThatWritesACommaAsDecimalPoint()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("nl-NL");
            ImportRows.CastValue(13037.88, "decimal").Should().Be(13037.88m);
            ImportRows.CastValue(125.7m, "decimal").Should().Be(125.7m);
            ImportRows.CastValue("13037.88", "decimal").Should().Be(13037.88m);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }
}
