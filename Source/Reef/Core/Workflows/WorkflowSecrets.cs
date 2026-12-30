using System.Text.Json;
using System.Text.Json.Nodes;
using Reef.Core.Nodes;
using Reef.Core.Nodes.Exceptions;
using Reef.Core.Nodes.Models;
using Reef.Core.Workflows.Catalogs;
using Reef.Core.Workflows.Models;
using Reef.Core.Secrets;
using Reef.Core.Services;

namespace Reef.Core.Workflows;

public sealed class WorkflowSecrets(EncryptionService encryption, ConnectionSecrets connections)
{
    public const string Masked = "[SECRET]";
    public const string AzureConnection = "Settings.connectionString";
    private static readonly string[] Targets = ["From", "Settings.url", "Settings.host", "Settings.port", "Settings.serviceUrl", "Settings.uncPath", "Settings.region"];

    // Header and query tables or objects, each value is encrypted on its own
    private static readonly Dictionary<string, string[]> SecretLists = new() { ["fetch"] = ["Settings.headers", "Settings.headerList", "Settings.query"] };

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
                    ConfigPath.Set(config, key, JsonValue.Create(encryption.Encrypt(key == AzureConnection ? Pinned(node.Id, key, text) : text)));
            }

            if (LostLists(node.Type, config, previous).ToList() is { Count: > 0 } lost)
                throw new NodeValidationException([.. lost.Select(key => new NodeError("Enter these values again", node.Id, key))]);
            foreach (var key in ListKeys(node.Type))
            {
                var kept = Kept(ConfigPath.Get(previous, key));
                foreach (var value in Values(ConfigPath.Get(config, key)))
                    value.Owner[value.Key] = value.Text is "" or Masked ? kept.GetValueOrDefault(value.Id) : encryption.Encrypt(value.Text);
            }
        }
    }

    private string Pinned(string nodeId, string key, string settings)
    {
        try
        {
            settings = connections.Pin(settings);
            connections.Fill(ConnectionSecrets.AzureBlob, settings);
            return settings;
        }
        catch (ArgumentException ex)
        {
            throw new NodeValidationException([new NodeError(ex.Message, nodeId, key)]);
        }
    }

    // Lists with a masked value that has no stored value of the same name and host
    internal static IEnumerable<string> LostLists(string type, JsonObject config, JsonObject? previous)
    {
        var sameHost = previous is not null && Host(config) == Host(previous);
        foreach (var key in ListKeys(type))
        {
            var kept = sameHost ? Kept(ConfigPath.Get(previous, key)) : [];
            if (Values(ConfigPath.Get(config, key)).Any(v => v.Text == Masked && !kept.ContainsKey(v.Id)))
                yield return key;
        }
    }

    // An address with an expression in its host only matches itself
    private static string Host(JsonObject config)
    {
        var url = ConfigPath.ToText(ConfigPath.Get(config, "Settings.url"));
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) && !uri.Authority.Contains('{') && uri.Host.Length > 0 ? uri.GetLeftPart(UriPartial.Authority) : url;
    }

    internal static bool Moved(JsonObject config, JsonObject previous) =>
        Targets.Any(t => ConfigPath.ToText(ConfigPath.Get(config, t)) != ConfigPath.ToText(ConfigPath.Get(previous, t)));

    public WorkflowDocument Mask(WorkflowDocument document)
    {
        foreach (var node in document.Nodes.Where(n => n.Config is not null))
        {
            foreach (var key in Keys(node.Type).Where(k => Text(ConfigPath.Get(node.Config, k)) is { Length: > 0 }))
                ConfigPath.Set(node.Config!, key, JsonValue.Create(Masked));
            foreach (var value in ListKeys(node.Type).SelectMany(k => Values(ConfigPath.Get(node.Config, k))))
                value.Owner[value.Key] = value.Text.Length > 0 ? Masked : null;
        }
        return document;
    }

    public JsonObject Reveal(WorkflowNodeDefinition definition, JsonObject config)
    {
        var fields = definition.Fields.Where(IsSecret).ToList();
        var lists = ListKeys(definition.Type).Where(k => ConfigPath.Get(config, k) is not null).ToList();
        if (lists.Count == 0 && !fields.Any(f => Text(ConfigPath.Get(config, f.Key)) is { Length: > 0 }))
            return config;

        var revealed = config.DeepClone().AsObject();
        foreach (var field in fields.Where(f => Text(ConfigPath.Get(config, f.Key)) is { Length: > 0 }))
            ConfigPath.Set(revealed, field.Key, JsonValue.Create(encryption.Decrypt(Text(ConfigPath.Get(config, field.Key))!)));
        foreach (var value in lists.SelectMany(k => Values(ConfigPath.Get(revealed, k))))
            value.Owner[value.Key] = encryption.IsEncrypted(value.Text) ? encryption.Decrypt(value.Text) : value.Text;
        return revealed;
    }

    private static Dictionary<string, string> Kept(JsonNode? list) => Values(list).Where(v => v.Text.Length > 0).ToDictionary(v => v.Id, v => v.Text);

    // Text values with an id of name and position under that name, a repeated name also counts its total
    private static List<(string Id, JsonObject Owner, string Key, string Text)> Values(JsonNode? list)
    {
        var values = list switch
        {
            JsonObject map => map.Select(p => (Name: p.Key, Owner: map, p.Key, Text: Text(p.Value))),
            JsonArray rows => rows.OfType<JsonObject>().Select(r => (Name: ConfigPath.ToText(r["name"]).Trim(), Owner: r, Key: "value", Text: Text(r["value"]))),
            _ => []
        };
        return [.. values.GroupBy(v => v.Name).SelectMany(g => g.Select((v, i) => (Id: $"{i}/{g.Count()} {v.Name}", v.Owner, v.Key, v.Text))).Where(v => v.Text is not null).Select(v => (v.Id, v.Owner, v.Key, v.Text!))];
    }

    private static string[] ListKeys(string type) => SecretLists.GetValueOrDefault(type) ?? [];

    private static IEnumerable<string> Keys(string type) => WorkflowNodeCatalog.Catalog.Find(type)?.Fields.Where(IsSecret).Select(f => f.Key).Distinct() ?? [];

    internal static bool IsSecret(NodeField field) => field.Kind == NodeFieldKinds.Password || field.Secret;

    private static string? Text(JsonNode? node) => node is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;
}
