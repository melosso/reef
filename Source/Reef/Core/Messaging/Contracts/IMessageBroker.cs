using Reef.Core.Messaging.Models;

namespace Reef.Core.Messaging.Contracts;

public interface IMessageBroker
{
    string Type { get; }

    // Throws ArgumentException for settings that cannot work
    void Validate(string connectionString);

    Task TestAsync(string connectionString, CancellationToken ct);

    // Runs until cancelled, throws if the connection is lost
    Task ConsumeAsync(string connectionString, MessageSource source, MessageReceiver receiver, CancellationToken ct);

    // Returns the error of each message that was not accepted
    Task<Dictionary<int, string>> PublishAsync(string connectionString, MessageTarget target, IReadOnlyList<BrokerMessage> messages, CancellationToken ct);
}
