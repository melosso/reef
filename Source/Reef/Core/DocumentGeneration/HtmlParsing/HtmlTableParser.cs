using HtmlAgilityPack;

namespace Reef.Core.DocumentGeneration.HtmlParsing;

/// <summary>
/// Parses HTML table elements into structured data for rendering
/// </summary>
public class HtmlTableParser
{
    // Text and tables in the order of the page
    public static List<HtmlBlock> Blocks(string html)
    {
        var blocks = new List<HtmlBlock>();
        while (html.IndexOf("<table", StringComparison.OrdinalIgnoreCase) is var start and >= 0)
        {
            AddText(html[..start]);
            var close = html.IndexOf("</table>", start, StringComparison.OrdinalIgnoreCase);
            var end = close < 0 ? html.Length : close + "</table>".Length;
            blocks.AddRange(ParseTables(html[start..end]).Select(t => new HtmlBlock(null, t)));
            html = html[end..];
        }
        AddText(html);
        return blocks;

        void AddText(string text)
        {
            if (!string.IsNullOrWhiteSpace(text))
                blocks.Add(new(text, null));
        }
    }

    public static List<TableData> ParseTables(string html)
    {
        var tables = new List<TableData>();

        var doc = new HtmlDocument();
        doc.LoadHtml(html);

        var tableNodes = doc.DocumentNode.SelectNodes("//table");
        if (tableNodes == null) return tables;

        foreach (var tableNode in tableNodes)
        {
            var tableData = new TableData();

            // Parse header row (thead > tr > th or first tr with th)
            var headerRow = tableNode.SelectSingleNode(".//thead/tr") ??
                           tableNode.SelectSingleNode(".//tr[th]");

            if (headerRow != null)
            {
                var headerCells = headerRow.SelectNodes(".//th");
                if (headerCells != null)
                {
                    tableData.Headers = headerCells.Select(cell => HtmlEntity.DeEntitize(cell.InnerText).Trim()).ToList();
                    tableData.ColumnCount = tableData.Headers.Count;
                }
            }

            // Parse data rows (tbody > tr or all tr elements without th)
            var bodyRows = tableNode.SelectNodes(".//tbody/tr") ??
                          tableNode.SelectNodes(".//tr[td]");

            if (bodyRows != null)
            {
                foreach (var row in bodyRows)
                {
                    var cells = row.SelectNodes(".//td");
                    if (cells != null)
                    {
                        var rowData = cells.Select(cell => HtmlEntity.DeEntitize(cell.InnerText).Trim()).ToList();
                        tableData.Rows.Add(rowData);

                        // Update column count if no headers
                        if (tableData.ColumnCount == 0)
                            tableData.ColumnCount = Math.Max(tableData.ColumnCount, rowData.Count);
                    }
                }
            }

            // Only add if table has data
            if (tableData.Headers.Any() || tableData.Rows.Any())
            {
                tables.Add(tableData);
            }
        }

        return tables;
    }
}

/// <summary>
/// Structured table data extracted from HTML
/// </summary>
public class TableData
{
    public List<string> Headers { get; set; } = new();
    public List<List<string>> Rows { get; set; } = new();
    public int ColumnCount { get; set; } = 0;
}
