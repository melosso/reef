using System.Text.Json.Nodes;
using Reef.Core.Exceptions;
using Reef.Core.Models;
using Reef.Core.Nodes;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Security;

/// <summary>
/// Restricts code and file system paths to administrators. Files are read and written as the Reef service account.
/// </summary>
public sealed class PrivilegedSettingsGuard(IHttpContextAccessor accessor)
{
    private static readonly string[] FileSystemDestinations = ["Local", "NetworkShare"];

    // A SQLite connection string contains a file path
    private static readonly string[] FileSystemConnections = ["Sqlite"];

    public void Check(string type, string? configurationJson, string? storedType, string? storedConfigurationJson) =>
        Require("File system destinations", FileSystem(type, configurationJson), storedType is null ? null : FileSystem(storedType, storedConfigurationJson));

    public void Check(WorkflowDocument workflow, WorkflowDocument? stored, bool allowCode = false) =>
        Require(allowCode ? "SSH steps and local file paths" : "Code steps, SSH steps and local file paths", Privileged(workflow, allowCode), stored is null ? null : Privileged(stored, allowCode));

    public void Check(Connection connection, Connection? stored) =>
        Require("SQLite connections", Connection(connection), stored is null ? null : Connection(stored));

    public void CheckSecret() => Require("Saved secrets", "", null);

    private void Require(string what, string? requested, string? current)
    {
        if (requested is null || requested == current || IsTrusted()) return;
        throw new PrivilegedSettingsException($"{what} can only be changed by an administrator.");
    }

    // Background work such as the scheduler has no request.
    private bool IsTrusted() => accessor.HttpContext is not { } context || context.User.IsInRole("Admin");

    private static string? Privileged(WorkflowDocument workflow, bool allowCode)
    {
        var parts = workflow.Nodes.OrderBy(n => n.Id, StringComparer.Ordinal).Select(n =>
        {
            var config = n.Config ?? new JsonObject();
            string Text(string key) => ConfigPath.ToText(ConfigPath.Get(config, key));
            return n.Type switch
            {
                "code" when !allowCode => Part(n.Id, Text("Code")),
                "ssh" => Part(n.Id, Text("SecretId"), Text("Operation"), Text("Command"), Text("Directory"), Text("TargetDirectory"), Text("RemotePath"), Text("FileName")),
                "fetch" when Text("From") is "Local" or "NetworkShare" || Text("Archive") == "true"
                    => Part(n.Id, Text("From"), Text("Path"), Text("Pattern"), Text("Settings"), Text("Archive"), Text("ArchiveFolder")),
                "write" when Text("To") == "LocalFile" => Part(n.Id, Text("FilePath")),
                _ => null
            };
        }).OfType<string>().ToList();
        return parts.Count == 0 ? null : string.Join("\n", parts);
    }

    // JSON escaping separates the values of each step
    private static string Part(params string[] values) => System.Text.Json.JsonSerializer.Serialize(values);

    private static string? FileSystem(string type, string? configurationJson) =>
        FileSystemDestinations.Contains(type, StringComparer.OrdinalIgnoreCase) ? $"{type}|{Normalize(configurationJson)}" : null;

    private static string? Connection(Connection connection) =>
        FileSystemConnections.Contains(connection.Type, StringComparer.OrdinalIgnoreCase)
            ? $"{connection.Type.ToLowerInvariant()}|{connection.ConnectionString?.Trim()}"
            : null;

    private static string Normalize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return "";
        try
        {
            return JsonNode.Parse(json)?.ToJsonString() ?? "";
        }
        catch (System.Text.Json.JsonException)
        {
            return json;
        }
    }
}
