namespace Reef.Core.Messaging.Models;

public sealed record BrokerMessage(byte[] Body, string? ContentType, Dictionary<string, string> Headers)
{
    public string? Id { get; init; }
    public string? Key { get; init; }
    public string? OrderKey { get; init; }
    // The broker may have delivered it before
    public bool Redelivered { get; init; }
}
