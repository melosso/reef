namespace Reef.Core.Secrets.Models;

public static class SecretTypes
{
    public const string Bearer = "Bearer";
    public const string Basic = "Basic";
    public const string ApiKey = "ApiKey";
    public const string ApiKeyQuery = "ApiKeyQuery";
    public const string ConnectionPassword = "ConnectionPassword";
    public const string SshPassword = "SshPassword";
    public const string SshKey = "SshKey";

    public static readonly string[] All = [Bearer, Basic, ApiKey, ApiKeyQuery, ConnectionPassword, SshPassword, SshKey];

    public static bool IsSsh(string type) => type is SshPassword or SshKey;
}
