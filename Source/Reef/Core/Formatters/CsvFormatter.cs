using Reef.Core.Formatters.Models;
using Serilog;

namespace Reef.Core.Formatters;

public class CsvFormatter(CsvStyle style) : IFormatter
{
    public async Task<(bool Success, long FileSizeBytes, string? ErrorMessage)> FormatAsync(List<Dictionary<string, object>> data, string outputPath)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
            await using var file = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None);
            // An empty result still gives a readable file
            await new CsvWriter(style).WriteAsync(file, data.Count == 0 ? ["No data"] : [.. data[0].Keys], data!);
            return (true, file.Length, null);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Could not write rows as CSV");
            return (false, 0, ex.Message);
        }
    }
}
