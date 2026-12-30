namespace Reef.Core.Ssh.Models;

// Encrypted in the Value of a secret. HostKey is empty until the first connection
public sealed record SshCredential(string Value, string? Passphrase = null, string? HostKey = null)
{
    // Keeps the value out of logs
    public override string ToString() => nameof(SshCredential);
}
