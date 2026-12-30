namespace Reef.Core.Secrets.Models;

public static class SecretTypes
{
    public const string Bearer = "Bearer";
    public const string Basic = "Basic";
    public const string ApiKey = "ApiKey";
    public const string ApiKeyQuery = "ApiKeyQuery";
    public const string ConnectionPassword = "ConnectionPassword";

    public static readonly string[] All = [Bearer, Basic, ApiKey, ApiKeyQuery, ConnectionPassword];
}
