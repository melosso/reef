using Reef.Core.Services;

namespace Reef.Helpers;

/// <summary>
/// Loads the .env file into the process environment. Variables that are already set take precedence.
/// </summary>
public static class EnvFile
{
    /// <summary>
    /// Returns the path of the loaded file, or null when there is none. Call before reading any setting.
    /// </summary>
    public static string? Load(string launchDirectory)
    {
        var path = new[] { EncryptionService.FindProjectRoot(AppContext.BaseDirectory), launchDirectory }
            .Select(folder => Path.Combine(folder, ".env")).FirstOrDefault(File.Exists);
        if (path is null)
            return null;

        try
        {
            foreach (var (name, value) in Missing(Parse(File.ReadLines(path)), EnvAliases.ReadEnvironment()))
                Environment.SetEnvironmentVariable(name, value);
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Logging is not configured yet
            Console.Error.WriteLine($"Cannot read {path}: {ex.Message}");
            return null;
        }
    }

    internal static Dictionary<string, string> Parse(IEnumerable<string> lines)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in lines.Select(l => l.Trim()).Where(l => !l.StartsWith('#')))
        {
            var cut = line.IndexOf('=');
            if (cut < 1) continue;

            var name = line[..cut].Trim();
            if (name.StartsWith("export ", StringComparison.Ordinal)) name = name[7..].Trim();
            if (name.Length > 0) values[name] = Value(line[(cut + 1)..].Trim());
        }
        return values;
    }

    // Any name form of a setting in the environment keeps the file from setting it
    internal static Dictionary<string, string> Missing(Dictionary<string, string> file, IReadOnlyDictionary<string, string> env)
    {
        var present = env.Where(e => !string.IsNullOrWhiteSpace(e.Value)).Select(e => Setting(e.Key)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return file.Where(f => f.Value.Length > 0 && !present.Contains(Setting(f.Key))).ToDictionary();
    }

    private static string Setting(string name) =>
        name is "DOTNET_ENVIRONMENT" or "ASPNETCORE_ENVIRONMENT" ? "environment" : EnvAliases.SettingName(name);

    private static string Value(string raw)
    {
        if (raw is ['"' or '\'', ..] && raw.IndexOf(raw[0], 1) is > 0 and var end)
            return raw[1..end];
        if (raw.StartsWith('#'))
            return "";
        var comment = raw.IndexOf(" #", StringComparison.Ordinal);
        return comment < 0 ? raw : raw[..comment].TrimEnd();
    }
}
