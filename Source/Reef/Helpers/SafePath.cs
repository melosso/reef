namespace Reef.Helpers;

/// <summary>
/// Confines user supplied file names and subfolders to the folder Reef writes to.
/// </summary>
public static class SafePath
{
    public static bool IsContainedRelative(string? path) =>
        string.IsNullOrEmpty(path)
        || (!Path.IsPathRooted(path) && !path.StartsWith('~')
            && !path.Split('/', '\\').Any(segment => segment == ".."));

    /// <summary>
    /// True for .env files, the .core folder and process details, which expose the keys of Reef.
    /// </summary>
    public static bool HoldsSecrets(string path)
    {
        var full = Path.GetFullPath(path);
        if (File.Exists(full) && File.ResolveLinkTarget(full, returnFinalTarget: true) is { } target)
            full = target.FullName;
        var name = Path.GetFileName(full);
        return name.Equals(".env", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith(".env.", StringComparison.OrdinalIgnoreCase)
            || full.Split('/', '\\').Contains(".core", StringComparer.OrdinalIgnoreCase)
            || (OperatingSystem.IsLinux() && full.StartsWith("/proc/", StringComparison.Ordinal));
    }

    public static void EnsureContainedRelative(string? path, string what)
    {
        if (!IsContainedRelative(path))
            throw new InvalidOperationException($"{what} must be a relative name without '..' segments.");
    }

    public static string Combine(string root, string relative)
    {
        var fullRoot = Path.GetFullPath(root);
        var full = Path.GetFullPath(Path.Combine(fullRoot, relative));
        var prefix = Path.EndsInDirectorySeparator(fullRoot) ? fullRoot : fullRoot + Path.DirectorySeparatorChar;
        if (!full.StartsWith(prefix, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new InvalidOperationException($"Path '{relative}' leaves the folder '{fullRoot}'.");
        return full;
    }
}
