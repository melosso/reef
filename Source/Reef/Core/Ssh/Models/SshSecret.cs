namespace Reef.Core.Ssh.Models;

public sealed record SshSecret(int Id, string Type, string Host, string User, SshCredential Credential);
