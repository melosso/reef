using System.Text.Json;
using System.Text.Json.Nodes;
using Reef.Core.Nodes;
using Reef.Core.Nodes.Exceptions;
using Reef.Core.Nodes.Models;
using Reef.Core.Workflows.Catalogs;
using Reef.Core.Workflows.Models;
using Reef.Core.Services;

namespace Reef.Core.Workflows;

public sealed class WorkflowSecrets(EncryptionService encryption)
{
    public const string Masked = "[SECRET]";
    private static readonly string[] Targets = ["From", "Settings.url", "Settings.host", "Settings.port", "Settings.serviceUrl", "Settings.uncPath", "Settings.region"];

    // Fields that hold a set of values, encrypted one by one so the shape survives: JSON objects of name and value
    private static readonly Dictionary<string, string[]> SecretMaps = new() { ["fetch"] = ["Settings.headers"] };

    // The same for lists of name and value rows, such as header and query tables
    private static readonly Dictionary<string, string[]> SecretRows = new() { ["fetch"] = ["Settings.headerList", "Settings.query"] };

    // Empty or masked input keeps secret
    public void Protect(WorkflowDocument document, WorkflowDocument? stored)
    {
        foreach (var node in document.Nodes)
        {
            if (node.Config is not { } config)
                continue;
            var previous = stored?.Nodes.FirstOrDefault(n => n.Id == node.Id && n.Type == node.Type)?.Config;
            var moved = previous is not null && Moved(config, previous);
            foreach (var key in Keys(node.Type))
            {
                if (Text(ConfigPath.Get(config, key)) is not { } text)
                    continue;
                var old = Text(ConfigPath.Get(previous, key)) ?? "";
                if (moved && old.Length > 0 && (text == Masked || text == old))
                    throw new NodeValidationException([new NodeError("Enter this secret again because the target changed", node.Id, key)]);
                if (text.Length == 0 || text == Masked || text == old)
                    ConfigPath.Set(config, key, old.Length > 0 ? JsonValue.Create(old) : null);
                else
                    ConfigPath.Set(config, key, JsonValue.Create(encryption.Encrypt(text)));
            }

            // Header and query values are encrypted one by one, and a masked entry keeps the stored value
            foreach (var key in MapKeys(node.Type))
                ProtectValues(ConfigPath.Get(config, key), ConfigPath.Get(previous, key), isRow: false);
            foreach (var key in RowKeys(node.Type))
                ProtectValues(ConfigPath.Get(config, key), ConfigPath.Get(previous, key), isRow: true);
        }
    }

    internal static bool Moved(JsonObject config, JsonObject previous) =>
        Targets.Any(t => ConfigPath.ToText(ConfigPath.Get(config, t)) != ConfigPath.ToText(ConfigPath.Get(previous, t)));

    public WorkflowDocument Mask(WorkflowDocument document)
    {
        foreach (var node in document.Nodes.Where(n => n.Config is not null))
        {
            foreach (var key in Keys(node.Type).Where(k => Text(ConfigPath.Get(node.Config, k)) is { Length: > 0 }))
                ConfigPath.Set(node.Config!, key, JsonValue.Create(Masked));
            foreach (var key in MapKeys(node.Type))
                MapValues(ConfigPath.Get(node.Config!, key), isRow: false, (text, _) => text.Length > 0 ? Masked : null);
            foreach (var key in RowKeys(node.Type))
                MapValues(ConfigPath.Get(node.Config!, key), isRow: true, (text, _) => text.Length > 0 ? Masked : null);
        }
        return document;
    }

    public JsonObject Reveal(WorkflowNodeDefinition definition, JsonObject config)
    {
        var fields = definition.Fields.Where(IsSecret).ToList();
        var mapKeys = MapKeys(definition.Type).ToList();
        var rowKeys = RowKeys(definition.Type).ToList();
        if (!fields.Any(f => Text(ConfigPath.Get(config, f.Key)) is { Length: > 0 })
            && !mapKeys.Any(k => ConfigPath.Get(config, k) is not null)
            && !rowKeys.Any(k => ConfigPath.Get(config, k) is not null))
            return config;

        var revealed = config.DeepClone().AsObject();
        foreach (var field in fields.Where(f => Text(ConfigPath.Get(config, f.Key)) is { Length: > 0 }))
            ConfigPath.Set(revealed, field.Key, JsonValue.Create(encryption.Decrypt(Text(ConfigPath.Get(config, field.Key))!)));
        foreach (var key in mapKeys)
            MapValues(ConfigPath.Get(revealed, key), isRow: false, (text, _) => RevealValue(text));
        foreach (var key in rowKeys)
            MapValues(ConfigPath.Get(revealed, key), isRow: true, (text, _) => RevealValue(text));
        return revealed;
    }

    private string RevealValue(string text) => encryption.IsEncrypted(text) ? encryption.Decrypt(text) : text;

    // Keeps every entry the stored node already holds when the input is masked or empty
    private void ProtectValues(JsonNode? incoming, JsonNode? previous, bool isRow)
    {
        MapValues(incoming, isRow, (text, stored) =>
            text.Length == 0 || text == Masked
                ? (string.IsNullOrEmpty(stored) ? null : stored)
                : encryption.Encrypt(text), previous);
    }

    // Applies a change to every name and value entry of a bag or of a row list
    private static void MapValues(JsonNode? node, bool isRow, Func<string, string, string?> transform, JsonNode? previous = null)
    {
        if (isRow)
        {
            if (node is not JsonArray rows) return;
            var previousRows = previous as JsonArray;
            for (var i = 0; i < rows.Count; i++)
                if (rows[i] is JsonObject row)
                    Mutate(row, "value", previousRows is not null && i < previousRows.Count ? previousRows[i]?["value"] : null, transform);
            return;
        }

        if (node is not JsonObject obj) return;
        var previousObject = previous as JsonObject;
        foreach (var (key, value) in obj.ToList())
            Mutate(obj, key, previousObject?[key], transform, value);
    }

    private static void Mutate(JsonObject parent, string key, JsonNode? stored, Func<string, string, string?> transform, JsonNode? current = null)
    {
        var value = current ?? parent[key];
        if (value is not JsonValue jsonValue || !jsonValue.TryGetValue<string>(out var text))
            return;
        var storedText = stored is JsonValue storedValue && storedValue.TryGetValue<string>(out var old) ? old : "";
        var result = transform(text, storedText);
        parent[key] = result is null ? null : JsonValue.Create(result);
    }

    private static IEnumerable<string> MapKeys(string type) => SecretMaps.GetValueOrDefault(type) ?? [];

    private static IEnumerable<string> RowKeys(string type) => SecretRows.GetValueOrDefault(type) ?? [];

    private static IEnumerable<string> Keys(string type) => WorkflowNodeCatalog.Catalog.Find(type)?.Fields.Where(IsSecret).Select(f => f.Key).Distinct() ?? [];

    internal static bool IsSecret(NodeField field) => field.Kind == NodeFieldKinds.Password || field.Secret;

    private static string? Text(JsonNode? node) => node is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;
}
