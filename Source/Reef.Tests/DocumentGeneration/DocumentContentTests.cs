using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using DocumentFormat.OpenXml.Wordprocessing;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Moq;
using Reef.Core.DocumentGeneration;
using Reef.Core.TemplateEngines;

namespace Reef.Tests.DocumentGeneration;

public class DocumentContentTests
{
    private const string Table = "<table><tr><th>Name</th></tr><tr><td>R&amp;D</td></tr></table>";

    [Theory(DisplayName = "Word files keep every table and text in order")]
    [InlineData(Table, "Table")]
    [InlineData(Table + Table, "Table,Table")]
    [InlineData(Table + "<p>After</p>", "Table,Paragraph")]
    [InlineData("<p>Before</p>" + Table + Table, "Paragraph,Table,Table")]
    [InlineData("<p>One</p><table></table><p>Two</p>" + Table, "Paragraph,Paragraph,Table")]
    public async Task WordOrder(string content, string expected)
    {
        using var file = new MemoryStream(await GenerateAsync(new DocxGenerator(), content, "Header"));
        using var word = WordprocessingDocument.Open(file, false);
        var body = word.MainDocumentPart!.Document!.Body!;

        string.Join(',', body.Elements().Where(e => e is not Paragraph || e.InnerText.Length > 0).Select(e => e.GetType().Name)).Should().Be(expected + ",SectionProperties");
        body.Descendants<TableCell>().Select(c => c.InnerText).Should().Contain("R&D");
        new OpenXmlValidator().Validate(word, TestContext.Current.CancellationToken).Select(e => $"{e.Path?.XPath}: {e.Description}").Should().BeEmpty();
    }

    [Fact(DisplayName = "Word files keep the space next to bold text")]
    public async Task WordSpaces()
    {
        using var file = new MemoryStream(await GenerateAsync(new DocxGenerator(), "Total <b>12</b> euro"));
        using var word = WordprocessingDocument.Open(file, false);

        word.MainDocumentPart!.Document!.Descendants<Text>().Where(t => t.Text.Trim() != t.Text).Should().HaveCount(2)
            .And.OnlyContain(t => t.Space! == DocumentFormat.OpenXml.SpaceProcessingModeValues.Preserve);
    }

    [Fact(DisplayName = "A PDF with only a table shows the table")]
    public async Task PdfTable()
    {
        var rows = string.Concat(Enumerable.Range(1, 120).Select(i => $"<tr><td>{i}</td></tr>"));

        var pdf = Encoding.Latin1.GetString(await GenerateAsync(new PdfGenerator(), $"<table>{rows}</table>"));

        Regex.Count(pdf, @"/Type\s*/Page\b").Should().BeGreaterThan(2);
    }

    [Fact(DisplayName = "Margins are the same in every server language")]
    public async Task Margins()
    {
        DocumentLayout? used = null;
        var generator = new Mock<IDocumentGenerator>();
        generator.Setup(g => g.GenerateAsync(It.IsAny<List<Dictionary<string, object>>>(), It.IsAny<DocumentLayout>(), It.IsAny<string>(), It.IsAny<DocumentOptions>()))
            .Callback((List<Dictionary<string, object>> _, DocumentLayout layout, string _, DocumentOptions? _) => used = layout).ReturnsAsync((true, 1L, null));
        var factory = Mock.Of<IDocumentGeneratorFactory>(f => f.GetGenerator(It.IsAny<string>()) == generator.Object);
        var configuration = new ConfigurationBuilder().Build();
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("nl-NL");
        try
        {
            await new DocumentTemplateEngine(new ScribanTemplateEngine(configuration), factory, configuration)
                .TransformAsync([], "{{! marginTop: 12.5 }}{{# content }}x{{/ content }}", useTemporaryDirectory: true);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }

        used!.PageSetup.Margins.Top.Should().Be(12.5f);
    }

    private static async Task<byte[]> GenerateAsync(IDocumentGenerator generator, string content, string? header = null)
    {
        var path = Path.GetTempFileName();
        try
        {
            var layout = new DocumentLayout { Sections = [new() { Name = "content", RenderedContent = content }] };
            if (header is not null)
                layout.Sections.Add(new() { Name = "header", RenderedContent = header });
            var (success, _, error) = await generator.GenerateAsync([], layout, path);
            success.Should().BeTrue(error);
            return await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
