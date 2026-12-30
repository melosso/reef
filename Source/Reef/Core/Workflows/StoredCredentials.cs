using System.Text.Json.Nodes;
using Reef.Core.Database;
using Reef.Core.Database.Records;
using Reef.Core.Models;
using Reef.Core.Secrets;
using Reef.Core.Services;

namespace Reef.Core.Workflows;

// Finds saved credentials a step cannot use, without contacting the service behind them
public sealed class StoredCredentials(ConnectionService connections, DestinationService destinations, SecretService secrets,
    DatabaseConnections databases, ConnectionSecrets references)
{
    public static readonly string[] Fields = ["ConnectionId", "DestinationId", "SecretId"];

    public async Task<string?> ProblemAsync(string field, int id, CancellationToken ct)
    {
        try
        {
            switch (field)
            {
                case "ConnectionId" when await connections.GetByIdAsync(id, ct) is { } connection:
                    await ParseAsync(connection, ct);
                    return FailedLastTest(connection) ? "failed its last test" : null;
                case "DestinationId" when await destinations.GetByIdForExecutionAsync(id, ct) is { } destination:
                    // An undecryptable configuration comes back as an _error object, a single unreadable field stays encrypted
                    return JsonNode.Parse(destination.ConfigurationJson) is JsonObject settings && !settings.ContainsKey("_error")
                        && !destination.ConfigurationJson.Contains(EncryptionService.EncryptedHeader, StringComparison.Ordinal) ? null : Unreadable;
                case "SecretId":
                    await secrets.RevealAsync(id, ct);
                    return null;
                default:
                    return null;
            }
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return Unreadable;
        }
    }

    private const string Unreadable = "cannot be read, enter its credentials again";

    private async Task ParseAsync(Connection connection, CancellationToken ct)
    {
        if (RecordConnection.Supports(connection.Type))
            RecordConnection.Parse(connection.Type, references.Open(connection.Type, connection.ConnectionString));
        else
            await using (await databases.CreateAsync(connection.Type, connection.ConnectionString, ct)) { }
    }

    // A save after the test makes the result outdated. The test time has no fraction of a second.
    private static bool FailedLastTest(Connection connection) =>
        connection.LastTestResult?.StartsWith("Failed", StringComparison.Ordinal) == true
        && connection.LastTestedAt?.AddSeconds(1) > connection.UpdatedAt;
}
