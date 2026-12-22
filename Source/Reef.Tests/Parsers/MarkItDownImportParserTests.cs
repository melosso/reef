using FluentAssertions;
using Reef.Core.Parsers;

namespace Reef.Tests.Parsers;

public class MarkItDownImportParserTests
{
    [Fact]
    public async Task Parse_MissingCli_ExplainsSetup()
    {
        var parser = new MarkItDownImportParser(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()));
        var ct = TestContext.Current.CancellationToken;
        var act = () => parser.ParseAsync(Stream.Null, new(), ct).ToListAsync(ct).AsTask();

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*MarkItDown*PATH*");
    }

    [Fact]
    public async Task Parse_ConverterOutput_ReturnsOneMarkdownRow()
    {
        if (OperatingSystem.IsWindows())
            Assert.Skip("Uses the Unix cat executable as a converter");
        using var input = new MemoryStream("# Café\n\nBody"u8.ToArray());
        var ct = TestContext.Current.CancellationToken;

        var rows = await new MarkItDownImportParser("/bin/cat").ParseAsync(input, new(), ct).ToListAsync(ct);

        rows.Should().ContainSingle().Which.Columns.Should().Contain("markdown", "# Café\n\nBody");
    }
}
