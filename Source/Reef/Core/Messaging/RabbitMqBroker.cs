using System.Globalization;
using System.Text;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;
using Reef.Core.Messaging.Contracts;
using Reef.Core.Messaging.Exceptions;
using Reef.Core.Messaging.Models;

namespace Reef.Core.Messaging;

public sealed class RabbitMqBroker : IMessageBroker
{
    private const int NotFound = 404;
    private const int PublishBatch = 500;

    public string Type => "RabbitMQ";

    public void Validate(string connectionString) => Address(connectionString);

    public async Task TestAsync(string connectionString, CancellationToken ct)
    {
        await using var connection = await ConnectAsync(connectionString, ct);
    }

    public async Task ConsumeAsync(string connectionString, MessageSource source, MessageReceiver receiver, CancellationToken ct)
    {
        await using var connection = await ConnectAsync(connectionString, ct);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: ct);
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        channel.ChannelShutdownAsync += (_, e) =>
        {
            ended.TrySetException(new MessageBrokerException($"RabbitMQ closed the connection. {e.ReplyText}"));
            return Task.CompletedTask;
        };
        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.UnregisteredAsync += (_, _) =>
        {
            ended.TrySetException(new MessageBrokerException($"RabbitMQ stopped sending from queue {source.Name}"));
            return Task.CompletedTask;
        };
        consumer.ReceivedAsync += async (_, e) =>
        {
            try
            {
                while (!await receiver.HasRoomAsync(ct))
                    await Task.Delay(TimeSpan.FromSeconds(1), ct);
                await receiver.StoreAsync(Read(e), ct);
                await channel.BasicAckAsync(e.DeliveryTag, multiple: false, ct);
            }
            catch (Exception ex)
            {
                ended.TrySetException(ex);
            }
        };
        try
        {
            await channel.BasicQosAsync(0, 1, global: false, ct);
            await channel.BasicConsumeAsync(source.Name, autoAck: false, consumer, ct);
        }
        catch (OperationInterruptedException ex)
        {
            throw Explain(ex, source.Name);
        }
        receiver.Ready();
        await ended.Task.WaitAsync(ct);
    }

    public async Task<Dictionary<int, string>> PublishAsync(string connectionString, MessageTarget target, IReadOnlyList<BrokerMessage> messages, CancellationToken ct)
    {
        await using var connection = await ConnectAsync(connectionString, ct);
        await using var channel = await connection.CreateChannelAsync(new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true), ct);
        var errors = new Dictionary<int, string>();
        if (target.Exchange.Length > 0)
            try
            {
                await channel.ExchangeDeclarePassiveAsync(target.Exchange, ct);
            }
            catch (OperationInterruptedException ex)
            {
                throw Explain(ex, target.Exchange);
            }
        foreach (var batch in messages.Index().Chunk(PublishBatch))
            foreach (var (index, error) in await Task.WhenAll(batch.Select(m => SendAsync(m.Index, m.Item))))
                if (error is not null)
                    errors[index] = error;
        return errors;

        async Task<(int, string?)> SendAsync(int index, BrokerMessage message)
        {
            var properties = new BasicProperties
            {
                ContentType = message.ContentType,
                MessageId = message.Id,
                Persistent = true,
                Headers = message.Headers.ToDictionary(h => h.Key, object? (h) => h.Value)
            };
            try
            {
                // Mandatory reports a missing queue as an error
                await channel.BasicPublishAsync(target.Exchange, target.Name, mandatory: true, properties, message.Body, ct);
                return (index, null);
            }
            catch (PublishException ex)
            {
                return (index, ex.IsReturn ? $"No queue receives messages for {target.Name}" : "RabbitMQ refused the message");
            }
        }
    }

    private static BrokerMessage Read(BasicDeliverEventArgs e) => new(
        e.Body.ToArray(),
        e.BasicProperties.ContentType,
        (e.BasicProperties.Headers ?? new Dictionary<string, object?>()).Where(h => h.Value is not (null or System.Collections.IList and not byte[] or System.Collections.IDictionary))
            .ToDictionary(h => h.Key, h => h.Value is byte[] bytes ? Encoding.UTF8.GetString(bytes) : Convert.ToString(h.Value, CultureInfo.InvariantCulture) ?? ""))
    {
        Id = e.BasicProperties.MessageId,
        Redelivered = e.Redelivered
    };

    private static Uri Address(string connectionString) =>
        Uri.TryCreate(connectionString.Trim(), UriKind.Absolute, out var uri) && uri.Scheme is "amqp" or "amqps" && uri.Host.Length > 0
            ? uri
            : throw new ArgumentException("Enter an address that starts with amqp:// or amqps://");

    private static async Task<IConnection> ConnectAsync(string connectionString, CancellationToken ct)
    {
        var address = Address(connectionString);
        try
        {
            return await new ConnectionFactory { Uri = address, ClientProvidedName = "Reef", AutomaticRecoveryEnabled = false, RequestedConnectionTimeout = TimeSpan.FromSeconds(10) }.CreateConnectionAsync(ct);
        }
        catch (BrokerUnreachableException ex)
        {
            throw new MessageBrokerException(ex.InnerException is AuthenticationFailureException or OperationInterruptedException
                ? "RabbitMQ refused the sign-in. Check the user, password and virtual host"
                : $"RabbitMQ does not answer at {address.Host}. Check the address and port", ex);
        }
    }

    private static MessageBrokerException Explain(OperationInterruptedException ex, string name) =>
        new(ex.ShutdownReason?.ReplyCode == NotFound ? $"{name} does not exist in RabbitMQ" : $"RabbitMQ refused access to {name}. {ex.ShutdownReason?.ReplyText}", ex);
}
