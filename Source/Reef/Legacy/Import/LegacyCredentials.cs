using System.Text.Json;
using Dapper;
using Microsoft.Data.Sqlite;
using Reef.Core.Services;
using Reef.Legacy.Import.Exceptions;

namespace Reef.Legacy.Import;

internal sealed class LegacyCredentials(string keyDirectory)
{
    private Func<string, string>? _decrypt;

    public int Verified { get; private set; }

    public async Task CheckAsync(SqliteConnection db, CancellationToken ct)
    {
        const string fields = """
            SELECT ConnectionString FROM Connections
            UNION ALL SELECT TotpSecret FROM Users
            UNION ALL SELECT PendingTotpSecret FROM Users
            UNION ALL SELECT BackupCodes FROM Users
            UNION ALL SELECT ClientSecretEncrypted FROM OidcSettings
            """;
        foreach (var value in await db.QueryAsync<string?>(new CommandDefinition(fields, cancellationToken: ct)))
            Read(value);
        foreach (var value in await db.QueryAsync<string>(new CommandDefinition("SELECT ConfigurationJson FROM Destinations", cancellationToken: ct)))
            CheckJson(value);
    }

    public string? CheckJson(string? value, JsonValueKind kind = JsonValueKind.Object)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        var json = Read(value)!;
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != kind)
                throw new JsonException();
            CheckNested(document.RootElement);
            return json;
        }
        catch (JsonException)
        {
            throw new ImportCheckException("Invalid provider or profile JSON.");
        }
    }

    private void CheckNested(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                Read(element.GetString());
                break;
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                    CheckNested(property.Value);
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                    CheckNested(item);
                break;
        }
    }

    private string? Read(string? value)
    {
        if (value is null || !value.StartsWith(EncryptionService.EncryptedHeader, StringComparison.Ordinal))
            return value;
        try
        {
            _decrypt ??= EncryptionService.OpenDecryptor(keyDirectory);
            var plain = _decrypt(value);
            Verified++;
            return plain;
        }
        catch (Exception)
        {
            throw new ImportCheckException("Credential verification failed. Check the original ENCRYPTION_KEY, .core directory and encrypted values.");
        }
    }
}
