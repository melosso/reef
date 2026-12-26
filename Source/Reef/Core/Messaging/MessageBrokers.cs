using Reef.Core.Messaging.Contracts;
using Reef.Core.Models;
using Reef.Core.Services;

namespace Reef.Core.Messaging;

public sealed class MessageBrokers(IEnumerable<IMessageBroker> brokers, EncryptionService encryption)
{
    public IMessageBroker? Find(string type) => brokers.FirstOrDefault(b => b.Type.Equals(type, StringComparison.OrdinalIgnoreCase));

    public string Settings(string connectionString) => encryption.DecryptField(connectionString) ?? "";

    public (IMessageBroker Broker, string Settings) Open(Connection? connection) => connection switch
    {
        null => throw new InvalidOperationException("The connection does not exist"),
        { IsActive: false } => throw new InvalidOperationException($"Connection {connection.Name} is turned off"),
        _ => (Find(connection.Type) ?? throw new InvalidOperationException($"Connection {connection.Name} is not RabbitMQ or Kafka"), Settings(connection.ConnectionString))
    };
}
