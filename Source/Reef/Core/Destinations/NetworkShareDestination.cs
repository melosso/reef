using System.Text.Json;
using System.Runtime.InteropServices;

namespace Reef.Core.Destinations;

/// <summary>
/// Network share destination - copies files to UNC paths (Windows SMB/CIFS shares); supports both Windows network shares and NFS mounts
/// </summary>
public class NetworkShareDestination : IDestination
{
    private static Serilog.ILogger Log => Serilog.Log.ForContext<NetworkShareDestination>();

    /// <summary>
    /// Save file to network share destination
    /// </summary>
    public async Task<(bool Success, string? FinalPath, string? ErrorMessage)> SaveAsync(
        string sourcePath,
        string destinationConfig)
    {
        try
        {
            if (!File.Exists(sourcePath))
            {
                return (false, null, "Source file not found");
            }

            var config = JsonSerializer.Deserialize<NetworkShareConfiguration>(destinationConfig);
            if (config == null)
            {
                return (false, null, "Invalid network share configuration");
            }

            // Handle both UncPath and BasePath for backward compatibility
            if (string.IsNullOrEmpty(config.UncPath) && !string.IsNullOrEmpty(config.BasePath))
            {
                config.UncPath = config.BasePath;
                Log.Debug("Using BasePath as UncPath: {UncPath}", config.UncPath);
            }

            // Validate configuration
            if (string.IsNullOrEmpty(config.UncPath))
            {
                return (false, null, "UNC path is required (e.g., \\\\server\\share or /mnt/nfs)");
            }

            // Build full destination path
            var uncPath = config.UncPath.TrimEnd('\\', '/');

            // Extract relative path from temp file (preserves subdirectories from filename template)
            var fileRelativePath = Reef.Helpers.TempPaths.Relative(sourcePath);

            // Build base destination path
            string destinationPath;
            if (!string.IsNullOrEmpty(config.SubFolder))
            {
                var subFolder = config.SubFolder.TrimStart('\\', '/');

                // Handle relative path if UseRelativePath is true
                // (For network shares, relative paths are relative to the share root)
                if (config.UseRelativePath)
                {
                    // For relative paths, we may want to resolve based on date/time
                    // For now, just clean and use as-is relative to share root
                    subFolder = subFolder.TrimStart('.', '/', '\\');
                    Log.Debug("Using relative subfolder path: {SubFolder}", subFolder);
                }

                // Combine: UNC path + subfolder + relative file path (includes subdirectories from template)
                destinationPath = Path.Combine(uncPath, subFolder, fileRelativePath);
            }
            else
            {
                // Combine: UNC path + relative file path (includes subdirectories from template)
                destinationPath = Path.Combine(uncPath, fileRelativePath);
            }

            Log.Information("Copying file to network share: {DestinationPath}", destinationPath);

            // Authenticate if credentials provided (Windows only)
            if (!string.IsNullOrEmpty(config.Username) && RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                // Note: For production, consider using WNetAddConnection2 via P/Invoke
                // For now, we assume the network share is already accessible or credentials are cached
                Log.Debug("Network share authentication with username: {Username}", config.Username);
            }

            // Ensure directory exists
            var directory = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrEmpty(directory))
            {
                if (!Directory.Exists(directory))
                {
                    Log.Debug("Creating directory: {Directory}", directory);
                    Directory.CreateDirectory(directory);
                }
            }

            await FileReplacer.ReplaceAsync(sourcePath, destinationPath, config.RetryCount ?? 3, TimeSpan.FromMilliseconds(config.RetryDelayMs ?? 1000));
            Log.Information("Successfully copied {Bytes} bytes to network share: {Destination}", new FileInfo(destinationPath).Length, destinationPath);
            return (true, destinationPath, null);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Network share copy failed: {Error}", ex.Message);
            return (false, null, $"Network share copy failed: {ex.Message}");
        }
    }
}

/// <summary>
/// Network share destination configuration
/// </summary>
public class NetworkShareConfiguration
{
    /// <summary>
    /// UNC path to network share (e.g., \\server\share or /mnt/nfs for NFS mounts)
    /// </summary>
    public string UncPath { get; set; } = string.Empty;

    /// <summary>
    /// Alternative to UncPath for backward compatibility with DestinationConfiguration
    /// </summary>
    public string? BasePath { get; set; }

    /// <summary>
    /// Optional subfolder within the share
    /// </summary>
    public string? SubFolder { get; set; }

    /// <summary>
    /// If true, SubFolder is treated as relative path (relative to share root)
    /// </summary>
    public bool UseRelativePath { get; set; } = false;

    /// <summary>
    /// Username for authentication (Windows SMB only)
    /// </summary>
    public string? Username { get; set; }

    /// <summary>
    /// Password for authentication (Windows SMB only)
    /// </summary>
    public string? Password { get; set; }

    /// <summary>
    /// Domain for authentication (Windows SMB only)
    /// </summary>
    public string? Domain { get; set; }

    /// <summary>
    /// Number of retry attempts for network issues (default: 3)
    /// </summary>
    public int? RetryCount { get; set; } = 3;

    /// <summary>
    /// Delay between retry attempts in milliseconds (default: 1000)
    /// </summary>
    public int? RetryDelayMs { get; set; } = 1000;
}
