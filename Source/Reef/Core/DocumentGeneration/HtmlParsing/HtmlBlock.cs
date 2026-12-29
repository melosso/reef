namespace Reef.Core.DocumentGeneration.HtmlParsing;

// Text or a table, never both
public record HtmlBlock(string? Text, TableData? Table);
