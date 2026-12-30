using System.Text.Json;
using Dapper;
using Microsoft.Data.Sqlite;
using Reef.Core.Nodes.Exceptions;
using Reef.Core.Nodes.Models;
using Reef.Core.Secrets.Models;
using Reef.Core.Services;
using Reef.Core.Ssh;
using Reef.Core.Ssh.Models;

namespace Reef.Core.Secrets;

public sealed class SecretService(DatabaseConfig config, EncryptionService encryption, ConnectionSecrets connections)
{
    public async Task<List<Secret>> ListAsync(CancellationToken ct = default)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        return [.. await db.QueryAsync<Secret>(new CommandDefinition("SELECT Id, Name, Type, '' AS Value, Host, KeyName, CreatedAt, UpdatedAt FROM Secrets ORDER BY Name", cancellationToken: ct))];
    }

    public async Task<Secret?> GetAsync(int id, CancellationToken ct = default) =>
        await ReadAsync(id, ct) is { } secret ? Masked(secret) : null;

    public async Task<HttpSecret?> RevealAsync(int id, CancellationToken ct = default) =>
        await ReadAsync(id, ct) is { } secret ? new HttpSecret(secret.Name, secret.Type, encryption.Decrypt(secret.Value), secret.Host, secret.KeyName) : null;

    public async Task<SshSecret?> RevealSshAsync(int id, CancellationToken ct = default) =>
        await ReadAsync(id, ct) is { } secret && SecretTypes.IsSsh(secret.Type)
            ? new SshSecret(id, secret.Type, secret.Host, secret.KeyName!, JsonSerializer.Deserialize<SshCredential>(encryption.Decrypt(secret.Value))!)
            : null;

    // Applies only while the secret has no host key and the same value
    public async Task SaveHostKeyAsync(SshSecret secret, string hostKey, CancellationToken ct = default)
    {
        if (await ReadAsync(secret.Id, ct) is not { } stored || JsonSerializer.Deserialize<SshCredential>(encryption.Decrypt(stored.Value)) != secret.Credential)
            return;
        await using var db = new SqliteConnection(config.ConnectionString);
        await db.ExecuteAsync(new CommandDefinition("UPDATE Secrets SET Value = @value WHERE Id = @Id AND Value = @old",
            new { secret.Id, old = stored.Value, value = Seal(secret.Credential with { HostKey = hostKey }) }, cancellationToken: ct));
    }

    private string Seal(SshCredential credential) => encryption.Encrypt(JsonSerializer.Serialize(credential));

    public async Task<int> CreateAsync(Secret secret, CancellationToken ct = default)
    {
        Prepare(secret, null);
        await using var db = new SqliteConnection(config.ConnectionString);
        return await db.ExecuteScalarAsync<int>(new CommandDefinition("""
            INSERT INTO Secrets (Name, Type, Value, Host, KeyName, CreatedAt, UpdatedAt)
            VALUES (@Name, @Type, @Value, @Host, @KeyName, @UpdatedAt, @UpdatedAt) RETURNING Id
            """, secret, cancellationToken: ct));
    }

    public async Task<Secret?> UpdateAsync(int id, Secret secret, CancellationToken ct = default)
    {
        if (await ReadAsync(id, ct) is not { } stored)
            return null;
        secret.Id = id;
        secret.CreatedAt = stored.CreatedAt;
        Prepare(secret, stored);
        await using var db = new SqliteConnection(config.ConnectionString);
        // A stored value only stays with the host it was read for
        var changed = await db.ExecuteAsync(new CommandDefinition("""
            UPDATE Secrets SET Name = @Name, Type = @Type, Value = @Value, Host = @Host, KeyName = @KeyName, UpdatedAt = @UpdatedAt
            WHERE Id = @Id AND (Value <> @Value OR Host = @Host)
            """, secret, cancellationToken: ct));
        return changed == 0 ? null : Masked(secret);
    }

    public async Task<bool> DeleteAsync(int id, CancellationToken ct = default) =>
        await connections.UsedByAsync(id, ct) is { } user
            ? throw new InvalidOperationException($"Cannot delete this secret while a {user} uses it.")
            : await WorkflowUse.DeleteAsync(config.ConnectionString, "Secrets", id, ct);

    private async Task<Secret?> ReadAsync(int id, CancellationToken ct)
    {
        await using var db = new SqliteConnection(config.ConnectionString);
        return await db.QuerySingleOrDefaultAsync<Secret>(new CommandDefinition("SELECT * FROM Secrets WHERE Id = @id", new { id }, cancellationToken: ct));
    }

    private void Prepare(Secret secret, Secret? stored)
    {
        var errors = new List<NodeError>();
        if (Api.RequiredName.Problem(secret.Name) is { } problem)
            errors.Add(new(problem, null, "Name"));
        else if (secret.Type == SecretTypes.ConnectionPassword && secret.Name.Contains("}}"))
            errors.Add(new("Remove }} from the name", null, "Name"));
        if (!SecretTypes.All.Contains(secret.Type))
            errors.Add(new("Choose a type", null, "Type"));
        if (secret.Type is SecretTypes.ApiKey or SecretTypes.ApiKeyQuery && string.IsNullOrWhiteSpace(secret.KeyName))
            errors.Add(new(secret.Type == SecretTypes.ApiKey ? "Enter the header name" : "Enter the parameter name", null, "KeyName"));
        var ssh = SecretTypes.IsSsh(secret.Type);
        if (ssh && string.IsNullOrWhiteSpace(secret.KeyName))
            errors.Add(new("Enter the user name", null, "KeyName"));
        var forConnection = secret.Type == SecretTypes.ConnectionPassword;
        var host = ssh ? Address(secret.Host) : forConnection ? ConnectionHosts.Normalize(secret.Host) : Origin(secret.Host);
        if (host is null)
            errors.Add(new(ssh ? "Enter a host such as server.example.com or server.example.com:2222" : forConnection ? "Enter a host such as db.example.com" : "Enter a host such as api.example.com", null, "Host"));
        if (string.IsNullOrEmpty(secret.Value) && stored is null)
            errors.Add(new("Enter the secret value", null, "Value"));
        else if (string.IsNullOrEmpty(secret.Value) && host != stored!.Host)
            errors.Add(new("Enter the value again because the host changed", null, "Value"));
        else if (string.IsNullOrEmpty(secret.Value) && secret.Type != stored!.Type && (ssh || SecretTypes.IsSsh(stored.Type)))
            errors.Add(new("Enter the value again because the type changed", null, "Value"));
        else if (string.IsNullOrEmpty(secret.Value) && !string.IsNullOrEmpty(secret.Passphrase))
            errors.Add(new("Enter the private key and the passphrase together", null, "Value"));
        else if (secret.Type == SecretTypes.SshKey && !string.IsNullOrEmpty(secret.Value) && KeyProblem(secret) is { } invalid)
            errors.Add(invalid);
        if (errors.Count > 0)
            throw new NodeValidationException(errors);

        secret.Name = secret.Name.Trim();
        secret.Host = host!;
        secret.KeyName = ssh || secret.Type is SecretTypes.ApiKey or SecretTypes.ApiKeyQuery ? secret.KeyName!.Trim() : null;
        secret.Value = string.IsNullOrEmpty(secret.Value) ? stored!.Value
            : ssh ? Seal(new(secret.Value, secret.Type == SecretTypes.SshKey ? secret.Passphrase : null))
            : encryption.Encrypt(secret.Value);
        secret.Passphrase = null;
        secret.UpdatedAt = DateTime.UtcNow;
    }

    private static NodeError? KeyProblem(Secret secret)
    {
        secret.Value = SshKeys.Normalize(secret.Value);
        try
        {
            using var key = SshKeys.Read(secret.Value, secret.Passphrase);
            return null;
        }
        catch (Renci.SshNet.Common.SshPassPhraseNullOrEmptyException)
        {
            return new("Enter the passphrase of the private key", null, "Passphrase");
        }
        catch (Exception)
        {
            return string.IsNullOrEmpty(secret.Passphrase)
                ? new("Enter a private key in OpenSSH or PEM format", null, "Value")
                : new("The private key or the passphrase is not valid", null, "Passphrase");
        }
    }

    // Host and port, 22 unless a port is typed
    private static string? Address(string? text) =>
        Uri.TryCreate($"ssh://{text?.Trim()}", UriKind.Absolute, out var uri) && uri.Host.Length > 0 && uri.UserInfo.Length == 0 && uri.PathAndQuery is "" or "/" && uri.Fragment.Length == 0
            ? $"{uri.Host}:{(uri.Port > 0 ? uri.Port : 22)}"
            : null;

    // Scheme, host and port, https unless http is typed
    private static string? Origin(string? text)
    {
        var typed = text?.Trim() ?? "";
        return typed.Length > 0 && Uri.TryCreate(typed.Contains("://") ? typed : $"https://{typed}", UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) && uri.Host.Length > 0 && uri.UserInfo.Length == 0
            ? uri.GetLeftPart(UriPartial.Authority)
            : null;
    }

    private static Secret Masked(Secret secret)
    {
        secret.Value = "";
        return secret;
    }
}
