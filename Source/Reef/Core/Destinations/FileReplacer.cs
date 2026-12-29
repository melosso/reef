namespace Reef.Core.Destinations;

// Readers see the old file or the complete new one, never a part
public static class FileReplacer
{
    public static async Task ReplaceAsync(string source, string target, int attempts, TimeSpan wait)
    {
        // A link keeps pointing at the same file
        if (File.Exists(target))
            target = File.ResolveLinkTarget(target, returnFinalTarget: true)?.FullName ?? target;
        var part = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(target))!, $".{Path.GetFileName(target)}.{Guid.NewGuid():N}.part");
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await using (var from = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true))
                await using (var to = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                    await from.CopyToAsync(to);
                File.Move(part, target, overwrite: true);
                return;
            }
            // Another program can hold the file for a moment
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                File.Delete(part);
                if (attempt >= attempts)
                    throw;
                Serilog.Log.Warning("Could not replace {File}, attempt {Attempt} of {Attempts}: {Error}", target, attempt, attempts, ex.Message);
                await Task.Delay(wait);
            }
        }
    }
}
