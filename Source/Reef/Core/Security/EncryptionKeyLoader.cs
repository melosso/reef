using Serilog;
using Reef.Helpers;

namespace Reef.Core.Security;

/// <summary>
/// Resolves ENCRYPTION_KEY or REEF_ENCRYPTION_KEY from the machine environment, the process environment or the fallback key.
/// </summary>
public static class EncryptionKeyLoader
{
    internal const string FallbackKey = "$REEF2.0_FallbackEncryptionKey_ChangeInProduction_MinLength32Chars#";

    private static readonly Lazy<string> Loaded = new(Load);

    public static string Key => Loaded.Value;

    // The fallback key is public. Secrets it protects are readable by anyone with the database and .core folder.
    public static void EnsureConfigured(bool isDevelopment, string resolvedKey)
    {
        if (!isDevelopment && resolvedKey == FallbackKey)
            throw new InvalidOperationException("ENCRYPTION_KEY is not set. Set it before starting Reef outside Development.");
    }

    private static string Load()
    {
        var envKey = EnvAliases.GetDirect("ENCRYPTION_KEY", name => Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.Machine));
        if (!string.IsNullOrWhiteSpace(envKey))
        {
            Log.Debug("Using encryption key from Windows system environment variable");
            return envKey;
        }

        envKey = EnvAliases.GetDirect("ENCRYPTION_KEY");
        if (!string.IsNullOrWhiteSpace(envKey))
        {
            Log.Debug("Using encryption key from process environment variable");
            return envKey;
        }

        Log.Warning("No ENCRYPTION_KEY variable found. Make sure to set it before using in production.");

        return FallbackKey;
    }
}
