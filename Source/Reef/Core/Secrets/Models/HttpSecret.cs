namespace Reef.Core.Secrets.Models;

// A decrypted secret for one request, sent to Host only
public sealed record HttpSecret(string Name, string Type, string Value, string Host, string? KeyName)
{
    // Keeps the value out of logs
    public override string ToString() => $"Secret {Name}";
}
