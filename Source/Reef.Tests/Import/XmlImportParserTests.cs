using System.Text;
using FluentAssertions;
using Reef.Core.Models;
using Reef.Core.Parsers;

namespace Reef.Tests.Import;

public class XmlImportParserTests
{
    private readonly XmlImportParser _parser = new();

    private static Stream ToStream(string text) =>
        new MemoryStream(Encoding.UTF8.GetBytes(text));

    private static ImportFormatConfig DefaultConfig() => new();

    private static async Task<List<ParsedRow>> CollectAsync(IAsyncEnumerable<ParsedRow> rows)
    {
        var result = new List<ParsedRow>();
        await foreach (var row in rows)
            result.Add(row);
        return result;
    }

    [Fact]
    public async Task ParseAsync_EntityExpansionBomb_ReportsAnError()
    {
        var xml = "<!DOCTYPE r [<!ENTITY a '" + new string('x', 1000) + "'><!ENTITY b '" + string.Concat(Enumerable.Repeat("&a;", 100)) + "'><!ENTITY c '"
            + string.Concat(Enumerable.Repeat("&b;", 50)) + "'>]><r><i><v>&c;</v></i></r>";

        var rows = await CollectAsync(_parser.ParseAsync(ToStream(xml), DefaultConfig(), TestContext.Current.CancellationToken));

        rows.Should().ContainSingle().Which.ParseError.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task ParseAsyncSimpleXmlExtractsChildElements()
    {
        var xml = """
            <Orders>
                <Order><Id>1</Id><Name>Alice</Name></Order>
                <Order><Id>2</Id><Name>Bob</Name></Order>
            </Orders>
            """;

        var rows = await CollectAsync(_parser.ParseAsync(ToStream(xml), DefaultConfig(), TestContext.Current.CancellationToken));

        rows.Should().HaveCount(2);
        rows[0].Columns["Id"].Should().Be("1");
        rows[0].Columns["Name"].Should().Be("Alice");
        rows[1].Columns["Id"].Should().Be("2");
    }

    [Fact]
    public async Task ParseAsyncWithRecordElementXPathUsesCustomXPath()
    {
        var xml = """
            <Root>
                <Items>
                    <Item><Code>A</Code></Item>
                    <Item><Code>B</Code></Item>
                </Items>
            </Root>
            """;

        var config = DefaultConfig();
        config.RecordElement = "//Item";

        var rows = await CollectAsync(_parser.ParseAsync(ToStream(xml), config, TestContext.Current.CancellationToken));

        rows.Should().HaveCount(2);
        rows[0].Columns["Code"].Should().Be("A");
        rows[1].Columns["Code"].Should().Be("B");
    }

    [Fact]
    public async Task ParseAsyncXmlWithAttributesExtractsAttributesWithAtPrefix()
    {
        var xml = """
            <Orders>
                <Order id="1" status="active"><Name>Alice</Name></Order>
            </Orders>
            """;

        var rows = await CollectAsync(_parser.ParseAsync(ToStream(xml), DefaultConfig(), TestContext.Current.CancellationToken));

        rows.Should().HaveCount(1);
        rows[0].Columns["@id"].Should().Be("1");
        rows[0].Columns["@status"].Should().Be("active");
        rows[0].Columns["Name"].Should().Be("Alice");
    }

    [Fact]
    public async Task ParseAsyncInvalidXmlReturnsParseErrorRow()
    {
        var xml = "<Orders><Order><Id>1</Id></Orders>"; // unclosed Order tag

        var rows = await CollectAsync(_parser.ParseAsync(ToStream(xml), DefaultConfig(), TestContext.Current.CancellationToken));

        rows.Should().HaveCount(1);
        rows[0].ParseError.Should().NotBeNull();
        rows[0].ParseError.Should().Contain("XML parse error");
    }

    [Fact]
    public async Task ParseAsyncInvalidXPathReturnsParseErrorRow()
    {
        var xml = "<Orders><Order><Id>1</Id></Order></Orders>";
        var config = DefaultConfig();
        config.RecordElement = "//[invalid";

        var rows = await CollectAsync(_parser.ParseAsync(ToStream(xml), config, TestContext.Current.CancellationToken));

        rows.Should().HaveCount(1);
        rows[0].ParseError.Should().NotBeNull();
        rows[0].ParseError.Should().Contain("XPath error");
    }

    [Fact]
    public async Task ParseAsyncNoMatchingElementsReturnsNoRows()
    {
        var xml = "<Orders><Order><Id>1</Id></Order></Orders>";
        var config = DefaultConfig();
        config.RecordElement = "//NonExistent";

        var rows = await CollectAsync(_parser.ParseAsync(ToStream(xml), config, TestContext.Current.CancellationToken));

        rows.Should().BeEmpty();
    }

    [Fact]
    public async Task ParseAsyncLineNumbersAssignedAreSequential()
    {
        var xml = """
            <Items>
                <Item><V>1</V></Item>
                <Item><V>2</V></Item>
                <Item><V>3</V></Item>
            </Items>
            """;

        var rows = await CollectAsync(_parser.ParseAsync(ToStream(xml), DefaultConfig(), TestContext.Current.CancellationToken));

        rows[0].LineNumber.Should().Be(1);
        rows[1].LineNumber.Should().Be(2);
        rows[2].LineNumber.Should().Be(3);
    }
}
