using System.Data.Common;
using System.Text.RegularExpressions;
using Dapper;
using Microsoft.Data.Sqlite;
using Reef.Core.Secrets.Models;
using Reef.Core.Services;

namespace Reef.Core.Secrets;

// Fills {{secret:Name}} in a connection string. The value only becomes a password and only goes to the hosts of the secret
public sealed partial class ConnectionSecrets(DatabaseConfig config, EncryptionService encryption)
{
    public const string AzureBlob = "AzureBlob";
    private static readonly string[] PasswordKeys = ["Password", "Pwd", "Token"];
    private static readonly string[] AzureKeys = ["DefaultEndpointsProtocol", "AccountName", "AccountKey", "SharedAccessSignature", "EndpointSuffix", "BlobEndpoint"];

    // Names become ids, so a renamed secret keeps working
    public string Pin(string settings) => NameReference().Replace(settings, match =>
    {
        using var db = new SqliteConnection(config.ConnectionString);
        var name = match.Groups[1].Value;
        var id = db.ExecuteScalar<int?>("SELECT Id FROM Secrets WHERE Name = @name", new { name }) ?? throw new ArgumentException($"Secret {name} does not exist");
        return $"{{{{secret#{id}}}}}";
    });

    public string Open(string type, string? stored) => Fill(type, encryption.DecryptField(stored) ?? "");

    public string Fill(string type, string settings)
    {
        settings = Pin(settings);
        if (IdReference().Matches(settings) is not { Count: > 0 } found)
            return settings;
        if (found.Count > 1)
            throw new ArgumentException("Use one secret in a connection string");
        var secret = Read(int.Parse(found[0].Groups[1].ValueSpan));
        var (filled, servers) = type.ToUpperInvariant() switch
        {
            "RABBITMQ" => Address(settings, found[0].Value, secret.Value),
            "AZUREBLOB" => Azure(settings, found[0].Value, secret.Value),
            _ => Pairs(type, settings, found[0].Value, secret.Value)
        };
        return ConnectionHosts.Allows(secret.Host, servers) ? filled : throw new ArgumentException($"Secret {secret.Name} may only be sent to {secret.Host}");
    }

    public async Task<string?> UsedByAsync(int id, CancellationToken ct)
    {
        const string sql = """
            SELECT 'connection' AS Kind, ConnectionString AS Value FROM Connections
            UNION ALL SELECT 'destination', ConfigurationJson FROM Destinations
            UNION ALL SELECT 'workflow', node.value ->> '$.config.Settings.connectionString' FROM Workflows w, json_each(w.DocumentJson, '$.nodes') node
            WHERE node.value ->> '$.config.Settings.connectionString' <> ''
            """;
        await using var db = new SqliteConnection(config.ConnectionString);
        foreach (var (kind, value) in await db.QueryAsync<(string Kind, string? Value)>(new CommandDefinition(sql, cancellationToken: ct)))
            if (Readable(value).Contains($"{{{{secret#{id}}}}}", StringComparison.Ordinal))
                return kind;
        return null;
    }

    // A record saved with another encryption key does not block a delete
    private string Readable(string? value)
    {
        try
        {
            return encryption.DecryptField(value) ?? "";
        }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or FormatException)
        {
            return "";
        }
    }

    private Secret Read(int id)
    {
        using var db = new SqliteConnection(config.ConnectionString);
        var secret = db.QuerySingleOrDefault<Secret>("SELECT * FROM Secrets WHERE Id = @id", new { id }) ?? throw new ArgumentException("The secret of this connection string does not exist");
        if (secret.Type != SecretTypes.ConnectionPassword)
            throw new ArgumentException($"Secret {secret.Name} is not a connection password");
        secret.Value = encryption.DecryptField(secret.Value)!;
        return secret;
    }

    private static (string, List<string>) Pairs(string type, string settings, string reference, string value)
    {
        DbConnectionStringBuilder pairs;
        try
        {
            pairs = new() { ConnectionString = settings };
        }
        catch (ArgumentException)
        {
            throw Invalid();
        }
        if (PasswordKeys.FirstOrDefault(k => pairs.TryGetValue(k, out var text) && (string)text == reference) is not { } key)
            throw Misplaced();
        // Hosts are read from the text that the driver receives
        pairs[key] = value;
        try
        {
            return (pairs.ConnectionString, ConnectionHosts.Of(type, pairs.ConnectionString));
        }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException or InvalidOperationException)
        {
            throw Invalid();
        }
    }

    private static (string, List<string>) Address(string settings, string reference, string value)
    {
        var marker = Guid.NewGuid().ToString("N");
        if (!Uri.TryCreate(settings.Replace(reference, marker).Trim(), UriKind.Absolute, out var uri) || uri.UserInfo.Split(':', 2) is not [_, var password] || password != marker)
            throw Misplaced();
        var filled = settings.Replace(reference, Uri.EscapeDataString(value));
        return (filled, ConnectionHosts.Of("RabbitMQ", filled));
    }

    private static (string, List<string>) Azure(string settings, string reference, string value)
    {
        var pairs = settings.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=', 2)).ToList();
        // Other settings can name a second address or a proxy
        if (pairs.Find(p => p.Length < 2 || !AzureKeys.Contains(p[0], StringComparer.OrdinalIgnoreCase)) is { } unknown)
            throw new ArgumentException($"Remove {unknown[0]}. Allowed settings with a secret are {string.Join(", ", AzureKeys)}");
        if (pairs.DistinctBy(p => p[0], StringComparer.OrdinalIgnoreCase).Count() < pairs.Count)
            throw new ArgumentException("Enter every setting once");
        string Get(string key) => pairs.Find(p => p[0].Equals(key, StringComparison.OrdinalIgnoreCase))?[1] ?? "";
        if (Get("AccountKey") != reference && Get("SharedAccessSignature") != reference)
            throw Misplaced();
        if (value.Contains(';'))
            throw new ArgumentException("An Azure account key cannot contain a semicolon");
        var scheme = Get("DefaultEndpointsProtocol") is { Length: > 0 } protocol ? protocol : "https";
        var suffix = Get("EndpointSuffix") is { Length: > 0 } end ? end : "core.windows.net";
        var server = ConnectionHosts.Address(Get("BlobEndpoint") is { Length: > 0 } endpoint ? endpoint : $"{scheme}://{Get("AccountName")}.blob.{suffix}");
        return (settings.Replace(reference, value), [server]);
    }

    private static ArgumentException Invalid() => new("The connection string is not valid");

    private static ArgumentException Misplaced() => new("Use a secret only as the complete password, token or account key");

    [GeneratedRegex(@"\{\{\s*secret:\s*(.+?)\s*\}\}", RegexOptions.IgnoreCase)]
    private static partial Regex NameReference();

    [GeneratedRegex(@"\{\{secret#(\d{1,9})\}\}")]
    private static partial Regex IdReference();
}
