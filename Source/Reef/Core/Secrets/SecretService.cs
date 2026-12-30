using Dapper;
using Microsoft.Data.Sqlite;
using Reef.Core.Nodes.Exceptions;
using Reef.Core.Nodes.Models;
using Reef.Core.Secrets.Models;
using Reef.Core.Services;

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
        var forConnection = secret.Type == SecretTypes.ConnectionPassword;
        var host = forConnection ? ConnectionHosts.Normalize(secret.Host) : Origin(secret.Host);
        if (host is null)
            errors.Add(new(forConnection ? "Enter a host such as db.example.com" : "Enter a host such as api.example.com", null, "Host"));
        if (string.IsNullOrEmpty(secret.Value) && stored is null)
            errors.Add(new("Enter the secret value", null, "Value"));
        else if (string.IsNullOrEmpty(secret.Value) && host != stored!.Host)
            errors.Add(new("Enter the value again because the host changed", null, "Value"));
        if (errors.Count > 0)
            throw new NodeValidationException(errors);

        secret.Name = secret.Name.Trim();
        secret.Host = host!;
        secret.KeyName = secret.Type is SecretTypes.ApiKey or SecretTypes.ApiKeyQuery ? secret.KeyName!.Trim() : null;
        secret.Value = string.IsNullOrEmpty(secret.Value) ? stored!.Value : encryption.Encrypt(secret.Value);
        secret.UpdatedAt = DateTime.UtcNow;
    }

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
