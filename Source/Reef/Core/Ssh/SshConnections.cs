using Reef.Core.Secrets;
using Reef.Core.Secrets.Models;
using Reef.Core.Ssh.Models;
using Reef.Core.Workflows.Exceptions;
using Renci.SshNet;
using ConnectionInfo = Renci.SshNet.ConnectionInfo;

namespace Reef.Core.Ssh;

public sealed class SshConnections(SecretService secrets)
{
    public Task<SshClient> ShellAsync(int secretId, CancellationToken ct) => OpenAsync(secretId, info => new SshClient(info), ct);

    public Task<SftpClient> FilesAsync(int secretId, CancellationToken ct) => OpenAsync(secretId, info => new SftpClient(info), ct);

    private async Task<T> OpenAsync<T>(int secretId, Func<ConnectionInfo, T> create, CancellationToken ct) where T : BaseClient
    {
        var secret = await secrets.RevealSshAsync(secretId, ct) ?? throw new NodeExecutionException("Select a secret of type SSH password or SSH private key");
        var client = create(Info(secret));
        var known = secret.Credential.HostKey;
        var seen = "";
        client.HostKeyReceived += (_, e) =>
        {
            seen = e.FingerPrintSHA256;
            e.CanTrust = known is null || known == seen;
        };
        try
        {
            await client.ConnectAsync(ct);
            if (known is null)
                await secrets.SaveHostKeyAsync(secret, seen, ct);
            return client;
        }
        catch (Exception ex)
        {
            client.Dispose();
            if (ct.IsCancellationRequested)
                throw new OperationCanceledException(ct);
            throw new NodeExecutionException(known is not null && seen.Length > 0 && known != seen
                ? $"The host key of {secret.Host} changed. Enter the value of the secret again to accept the new host key"
                : $"SSH connection failed: {ex.Message}");
        }
    }

    private static ConnectionInfo Info(SshSecret secret)
    {
        var address = new Uri($"ssh://{secret.Host}");
        AuthenticationMethod method = secret.Type == SecretTypes.SshKey
            ? new PrivateKeyAuthenticationMethod(secret.User, SshKeys.Read(secret.Credential.Value, secret.Credential.Passphrase))
            : new PasswordAuthenticationMethod(secret.User, secret.Credential.Value);
        return new(address.IdnHost, address.Port, secret.User, method);
    }
}
