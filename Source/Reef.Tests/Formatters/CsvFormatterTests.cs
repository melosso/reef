using FluentAssertions;
using Reef.Core.Formatters;

namespace Reef.Tests.Formatters;

public class CsvFormatterTests
{
    [Theory]
    [InlineData("=cmd|'/c calc'!A0", "'=cmd|'/c calc'!A0")]
    [InlineData("=SUM(A1,A2)", "\"'=SUM(A1,A2)\"")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    [InlineData("-2+3", "'-2+3")]
    [InlineData("\t=1", "'\t=1")]
    [InlineData("-5", "-5")]
    [InlineData("-5,00", "\"-5,00\"")]
    [InlineData("+31612345678", "+31612345678")]
    [InlineData("-", "-")]
    [InlineData("a=b", "a=b")]
    [InlineData("say \"hi\"", "\"say \"\"hi\"\"\"")]
    [InlineData(null, "")]
    public void Text_FormulaStart_IsPrefixedUnlessNumeric(string? value, string expected) =>
        new CsvWriter(new()).Cell(value).Should().Be(expected);

    [Fact]
    public async Task FormatAsync_FormulaInHeaderAndCell_PrefixesBothAndKeepsNumbers()
    {
        var path = Path.GetTempFileName();
        try
        {
            await new CsvFormatter(new()).FormatAsync([new() { ["=a"] = "=b", ["n"] = -2 }], path);

            (await File.ReadAllLinesAsync(path, TestContext.Current.CancellationToken)).Should().Equal("'=a,n", "'=b,-2");
        }
        finally
        {
            File.Delete(path);
        }
    }
}
