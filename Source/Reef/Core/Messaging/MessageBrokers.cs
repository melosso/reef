using Reef.Core.Messaging.Contracts;
using Reef.Core.Models;
using Reef.Core.Secrets;

namespace Reef.Core.Messaging;

public sealed class MessageBrokers(IEnumerable<IMessageBroker> brokers, ConnectionSecrets secrets)
{
    public IMessageBroker? Find(string type) => brokers.FirstOrDefault(b => b.Type.Equals(type, StringComparison.OrdinalIgnoreCase));

    public string Settings(string type, string connectionString) => secrets.Open(type, connectionString);

    public (IMessageBroker Broker, string Settings) Open(Connection? connection) => connection switch
    {
        null => throw new InvalidOperationException("The connection does not exist"),
        { IsActive: false } => throw new InvalidOperationException($"Connection {connection.Name} is turned off"),
        _ => (Find(connection.Type) ?? throw new InvalidOperationException($"Connection {connection.Name} is not RabbitMQ or Kafka"), Settings(connection.Type, connection.ConnectionString))
    };
}
