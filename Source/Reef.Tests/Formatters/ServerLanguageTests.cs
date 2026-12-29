using System.Globalization;
using FluentAssertions;
using Reef.Core.Formatters;

namespace Reef.Tests.Formatters;

public class ServerLanguageTests
{
    public static readonly TheoryData<string> Languages = new("nl-NL", "fi-FI", "th-TH", "ar-SA", "sv-SE");

    [Theory(DisplayName = "Files are the same in every server language")]
    [MemberData(nameof(Languages))]
    public async Task SameFile(string language)
    {
        foreach (var formatter in new IFormatter[] { new CsvFormatter(new()), new XmlFormatter(), new JsonFormatter(), new YamlFormatter() })
            (await WriteAsync(formatter, language)).Should().Be(await WriteAsync(formatter, ""), $"{formatter.GetType().Name} in {language}");
    }

    private static async Task<string> WriteAsync(IFormatter formatter, string language)
    {
        var path = Path.GetTempFileName();
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(language);
        try
        {
            var row = new Dictionary<string, object>
            {
                ["total"] = -1234.5m, ["rate"] = 0.25d, ["part"] = 1.5f, ["count"] = -7,
                ["at"] = new DateTime(2026, 12, 29, 14, 5, 6), ["sent"] = new DateTimeOffset(2026, 12, 29, 14, 5, 6, TimeSpan.Zero),
                ["day"] = new DateOnly(2026, 12, 29), ["time"] = new TimeOnly(14, 5, 6)
            };
            (await formatter.FormatAsync([row], path)).ErrorMessage.Should().BeNull();
            return await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
            File.Delete(path);
        }
    }
}
