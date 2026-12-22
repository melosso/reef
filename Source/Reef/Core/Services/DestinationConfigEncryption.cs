using System.Text.Json;
using System.Text.Json.Nodes;
using Reef.Core.Models;
using Serilog;

namespace Reef.Core.Services;

/// <summary>
/// Handles selective encryption of sensitive fields within destination configurations; ensures secrets like passwords, tokens, and keys are encrypted at rest
/// </summary>
public class DestinationConfigEncryption
{
    private readonly EncryptionService _encryption;
    private const string MaskedValue = "[SECRET]";

    // Define which fields should be encrypted for each destination type
    // IMPORTANT: All keys must be lowercase to match ToLowerInvariant() comparison
    private static readonly Dictionary<DestinationType, HashSet<string>> SecretFields = new()
    {
        [DestinationType.Http] = new() { "authtoken", "password", "username" },
        [DestinationType.S3] = new() { "accesskey", "secretkey" },
        [DestinationType.AzureBlob] = new() { "connectionstring" },
        [DestinationType.Ftp] = new() { "password", "username" },
        [DestinationType.Sftp] = new() { "password", "username", "privatekeypath", "privatekey", "privatekeypassphrase" },
        [DestinationType.Email] = new() { "smtppassword", "smtpusername", "password", "resendapikey", "sendgridapikey", "oauthtoken", "oauthclientsecret" },
        [DestinationType.NetworkShare] = new() { "password", "username" },
        [DestinationType.Local] = new() { }, // No secrets for local
        [DestinationType.WebDav] = new() { "password", "username" }
    };

    // Fields whose own entries are secret, such as a header bag. Every value is handled on its own.
    private static readonly Dictionary<DestinationType, HashSet<string>> SecretMaps = new()
    {
        [DestinationType.Http] = new() { "headers", "customproperties" }
    };

    public DestinationConfigEncryption(EncryptionService encryption)
    {
        _encryption = encryption;
    }

    /// <summary>
    /// Encrypt secret fields within a destination configuration JSON; only encrypts fields that are marked as secrets for the given destination type
    /// </summary>
    public string EncryptSecretFields(string configJson, DestinationType type)
    {
        if (string.IsNullOrWhiteSpace(configJson))
            return configJson;

        try
        {
            Log.Debug("Encrypting secret fields for {DestinationType}, config length: {Length}", type, configJson.Length);

            var jsonNode = JsonNode.Parse(configJson);
            if (jsonNode == null)
            {
                Log.Warning("JSON parsing returned null for {DestinationType}", type);
                return configJson;
            }

            var secretFieldNames = GetSecretFields(type);
            var secretMapNames = GetSecretMaps(type);
            Log.Debug("Secret fields for {DestinationType}: {Fields}", type, string.Join(", ", secretFieldNames));

            EncryptFieldsRecursive(jsonNode, secretFieldNames, secretMapNames);

            var result = jsonNode.ToJsonString();
            Log.Debug("Encrypted config length: {Length}", result.Length);
            return result;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to encrypt secret fields for {DestinationType}. Config: {Config}", type, configJson);
            return configJson;
        }
    }

    /// <summary>
    /// Decrypt secret fields within a destination configuration JSON
    /// </summary>
    public string DecryptSecretFields(string configJson, DestinationType type)
    {
        if (string.IsNullOrWhiteSpace(configJson))
            return configJson;

        try
        {
            var jsonNode = JsonNode.Parse(configJson);
            if (jsonNode == null)
                return configJson;

            var secretFieldNames = GetSecretFields(type);
            var secretMapNames = GetSecretMaps(type);
            DecryptFieldsRecursive(jsonNode, secretFieldNames, secretMapNames);

            return jsonNode.ToJsonString();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to decrypt secret fields for {DestinationType}", type);
            return configJson;
        }
    }

    /// <summary>
    /// Mask secret fields for display in the UI; replaces secret values with a placeholder to prevent exposure
    /// </summary>
    public string MaskSecretFields(string configJson, DestinationType type)
    {
        if (string.IsNullOrWhiteSpace(configJson))
            return configJson;

        try
        {
            Log.Debug("Masking secret fields for {DestinationType}", type);

            var jsonNode = JsonNode.Parse(configJson);
            if (jsonNode == null)
            {
                Log.Warning("JSON parsing returned null while masking for {DestinationType}", type);
                return configJson;
            }

            var secretFieldNames = GetSecretFields(type);
            var secretMapNames = GetSecretMaps(type);
            MaskFieldsRecursive(jsonNode, secretFieldNames, secretMapNames);

            return jsonNode.ToJsonString();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to mask secret fields for {DestinationType}. Config: {Config}", type, configJson);
            return configJson;
        }
    }

    /// <summary>
    /// Merge incoming configuration from UI with existing encrypted configuration; only updates fields that have changed (not masked values)
    /// </summary>
    public string MergeWithExisting(string incomingConfigJson, string existingConfigJson, DestinationType type)
    {
        if (string.IsNullOrWhiteSpace(existingConfigJson))
            return incomingConfigJson;

        if (string.IsNullOrWhiteSpace(incomingConfigJson))
            return existingConfigJson;

        try
        {
            var incoming = JsonNode.Parse(incomingConfigJson);
            var existing = JsonNode.Parse(existingConfigJson);

            if (incoming == null || existing == null)
                return incomingConfigJson;

            var secretFieldNames = GetSecretFields(type);
            var secretMapNames = GetSecretMaps(type);
            MergeFieldsRecursive(incoming, existing, secretFieldNames, secretMapNames);

            return incoming.ToJsonString();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to merge configurations for {DestinationType}", type);
            return incomingConfigJson;
        }
    }

    /// <summary>
    /// Encrypt, decrypt, mask or merge an endpoint header bag; the bag is a JSON object of header name to value, so each value is handled on its own
    /// </summary>
    public string? ProtectHeaders(string? headersJson) => TransformHeaders(headersJson,
        text => string.IsNullOrWhiteSpace(text) || _encryption.IsEncrypted(text) ? text : _encryption.Encrypt(text));

    public string? RevealHeaders(string? headersJson) => TransformHeaders(headersJson,
        text => string.IsNullOrWhiteSpace(text) || !_encryption.IsEncrypted(text) ? text : _encryption.Decrypt(text));

    public string? MaskHeaders(string? headersJson) => TransformHeaders(headersJson, _ => MaskedValue);

    public string? MergeHeaders(string? incomingJson, string? storedJson)
    {
        var incoming = ParseHeaders(incomingJson);
        var stored = ParseHeaders(storedJson);
        if (incoming is null || stored is null)
            return incomingJson;

        foreach (var (key, value) in incoming.ToList())
            if (value is JsonValue jsonValue && jsonValue.TryGetValue<string>(out var text)
                && text == MaskedValue && stored[key] is { } kept)
                incoming[key] = kept.DeepClone();

        return incoming.ToJsonString();
    }

    private string? TransformHeaders(string? headersJson, Func<string, string> transform)
    {
        if (ParseHeaders(headersJson) is not { } headers)
            return headersJson;
        MapValues(headers, transform);
        return headers.ToJsonString();
    }

    private static JsonObject? ParseHeaders(string? headersJson)
    {
        if (string.IsNullOrWhiteSpace(headersJson))
            return null;
        try { return JsonNode.Parse(headersJson) as JsonObject; }
        catch (JsonException) { return null; }
    }

    private HashSet<string> GetSecretFields(DestinationType type)
    {
        return SecretFields.GetValueOrDefault(type, new HashSet<string>());
    }

    private HashSet<string> GetSecretMaps(DestinationType type)
    {
        return SecretMaps.GetValueOrDefault(type, new HashSet<string>());
    }

    // Applies a change to every string entry of a secret bag, so the bag keeps its shape
    private static void MapValues(JsonObject bag, Func<string, string> transform)
    {
        foreach (var (key, value) in bag.ToList())
        {
            if (value is JsonValue jsonValue && jsonValue.TryGetValue<string>(out var text))
                bag[key] = transform(text);
        }
    }

    private void EncryptFieldsRecursive(JsonNode? node, HashSet<string> secretFields, HashSet<string> secretMaps)
    {
        if (node is JsonObject obj)
        {
            foreach (var kvp in obj.ToList())
            {
                var key = kvp.Key;
                var value = kvp.Value;

                if (value is JsonObject bag && secretMaps.Contains(key.ToLowerInvariant()))
                {
                    MapValues(bag, text => string.IsNullOrWhiteSpace(text) || _encryption.IsEncrypted(text) ? text : _encryption.Encrypt(text));
                    EncryptFieldsRecursive(bag, secretFields, secretMaps);
                }
                // Check if this field is a secret (case-insensitive)
                else if (secretFields.Contains(key.ToLowerInvariant()) && value is JsonValue jsonValue)
                {
                    try
                    {
                        // Try to get as string, skip if not a string
                        if (jsonValue.TryGetValue<string>(out var stringValue))
                        {
                            if (!string.IsNullOrWhiteSpace(stringValue) && !_encryption.IsEncrypted(stringValue))
                            {
                                // Encrypt the value
                                obj[key] = _encryption.Encrypt(stringValue);
                                Log.Debug("Encrypted field: {Field}", key);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Debug(ex, "Could not encrypt field {Field}, skipping", key);
                    }
                }
                else if (value is JsonObject || value is JsonArray)
                {
                    // Recurse into nested objects/arrays
                    EncryptFieldsRecursive(value, secretFields, secretMaps);
                }
            }
        }
        else if (node is JsonArray array)
        {
            foreach (var item in array)
            {
                EncryptFieldsRecursive(item, secretFields, secretMaps);
            }
        }
    }

    private void DecryptFieldsRecursive(JsonNode? node, HashSet<string> secretFields, HashSet<string> secretMaps)
    {
        if (node is JsonObject obj)
        {
            foreach (var kvp in obj.ToList())
            {
                var key = kvp.Key;
                var value = kvp.Value;

                if (value is JsonObject bag && secretMaps.Contains(key.ToLowerInvariant()))
                {
                    MapValues(bag, text => string.IsNullOrWhiteSpace(text) || !_encryption.IsEncrypted(text) ? text : _encryption.Decrypt(text));
                    DecryptFieldsRecursive(bag, secretFields, secretMaps);
                }
                // Check if this field is a secret (case-insensitive)
                else if (secretFields.Contains(key.ToLowerInvariant()) && value is JsonValue jsonValue)
                {
                    try
                    {
                        // Try to get as string, skip if not a string
                        if (jsonValue.TryGetValue<string>(out var stringValue))
                        {
                            if (!string.IsNullOrWhiteSpace(stringValue) && _encryption.IsEncrypted(stringValue))
                            {
                                // Decrypt the value
                                obj[key] = _encryption.Decrypt(stringValue);
                                Log.Debug("Decrypted field: {Field}", key);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Debug(ex, "Could not decrypt field {Field}, skipping", key);
                    }
                }
                else if (value is JsonObject || value is JsonArray)
                {
                    // Recurse into nested objects/arrays
                    DecryptFieldsRecursive(value, secretFields, secretMaps);
                }
            }
        }
        else if (node is JsonArray array)
        {
            foreach (var item in array)
            {
                DecryptFieldsRecursive(item, secretFields, secretMaps);
            }
        }
    }

    private void MaskFieldsRecursive(JsonNode? node, HashSet<string> secretFields, HashSet<string> secretMaps)
    {
        if (node is JsonObject obj)
        {
            foreach (var kvp in obj.ToList())
            {
                var key = kvp.Key;
                var value = kvp.Value;

                if (value is JsonObject bag && secretMaps.Contains(key.ToLowerInvariant()))
                {
                    MapValues(bag, _ => MaskedValue);
                    MaskFieldsRecursive(bag, secretFields, secretMaps);
                }
                // Check if this field is a secret (case-insensitive)
                else if (secretFields.Contains(key.ToLowerInvariant()))
                {
                    try
                    {
                        // Always mask secret fields, regardless of their current value
                        // This way the frontend knows the field exists but shouldn't see its value
                        if (value is JsonValue jsonValue)
                        {
                            obj[key] = MaskedValue;
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Debug(ex, "Could not mask field {Field}, skipping", key);
                    }
                }
                else if (value is JsonObject || value is JsonArray)
                {
                    // Recurse into nested objects/arrays
                    MaskFieldsRecursive(value, secretFields, secretMaps);
                }
            }
        }
        else if (node is JsonArray array)
        {
            foreach (var item in array)
            {
                MaskFieldsRecursive(item, secretFields, secretMaps);
            }
        }
    }

    private void MergeFieldsRecursive(JsonNode? incoming, JsonNode? existing, HashSet<string> secretFields, HashSet<string> secretMaps)
    {
        if (incoming is JsonObject incomingObj && existing is JsonObject existingObj)
        {
            foreach (var kvp in incomingObj.ToList())
            {
                var key = kvp.Key;
                var incomingValue = kvp.Value;

                // A masked bag keeps every entry the stored configuration already holds
                if (incomingValue is JsonObject incomingBag && secretMaps.Contains(key.ToLowerInvariant())
                    && existingObj[key] is JsonObject existingBag)
                {
                    foreach (var (entryKey, entryValue) in incomingBag.ToList())
                        if (entryValue is JsonValue jsonEntry && jsonEntry.TryGetValue<string>(out var entryText)
                            && entryText == MaskedValue && existingBag[entryKey] is { } stored)
                            incomingBag[entryKey] = stored.DeepClone();
                    MergeFieldsRecursive(incomingBag, existingBag, secretFields, secretMaps);
                    continue;
                }

                // Check if this field is a secret
                if (secretFields.Contains(key.ToLowerInvariant()) && incomingValue is JsonValue jsonValue)
                {
                    try
                    {
                        // Try to get as string
                        if (jsonValue.TryGetValue<string>(out var stringValue))
                        {
                            // If the incoming value is the masked placeholder, use the existing encrypted value
                            if (stringValue == MaskedValue && existingObj.ContainsKey(key))
                            {
                                incomingObj[key] = existingObj[key]?.DeepClone();
                                Log.Debug("Preserved existing encrypted value for field: {Field}", key);
                            }
                            // If it's a new value (not masked), it will be encrypted later
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Debug(ex, "Could not merge field {Field}, keeping incoming value", key);
                    }
                }
                else if (incomingValue is JsonObject && existingObj.ContainsKey(key) && existingObj[key] is JsonObject)
                {
                    // Recurse into nested objects
                    MergeFieldsRecursive(incomingValue, existingObj[key], secretFields, secretMaps);
                }
            }
        }
    }
}
