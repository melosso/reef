using System.Text;
using Confluent.Kafka;
using RabbitMQ.Client;

namespace Reef.Tests.Api;

// Reads and writes a real queue or topic without the Reef clients
public sealed class TestQueue(string type)
{
    public string Name { get; } = $"reef-test-{Guid.NewGuid():N}";

    private static string? Rabbit => Environment.GetEnvironmentVariable("RABBITMQ_TEST_URL");
    private static string? Kafka => Environment.GetEnvironmentVariable("KAFKA_TEST_SERVERS");

    public string Settings => type == "Kafka" ? $"Servers={Kafka}" : Rabbit!;

    public static void Require(string type) =>
        Assert.SkipUnless((type == "Kafka" ? Kafka : Rabbit) is { Length: > 0 }, $"Set {(type == "Kafka" ? "KAFKA_TEST_SERVERS" : "RABBITMQ_TEST_URL")} to run this test");

    public async Task<TestQueue> CreateAsync(CancellationToken ct)
    {
        if (type == "Kafka")
        {
            using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = Kafka }).Build();
            await admin.CreateTopicsAsync([new() { Name = Name, NumPartitions = 1, ReplicationFactor = 1 }]);
            return this;
        }
        await using var connection = await new ConnectionFactory { Uri = new(Rabbit!) }.CreateConnectionAsync(ct);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: ct);
        await channel.QueueDeclareAsync(Name, durable: true, exclusive: false, autoDelete: false, arguments: new Dictionary<string, object?> { ["x-expires"] = 600_000 }, cancellationToken: ct);
        return this;
    }

    public async Task SendAsync(string body, CancellationToken ct, string? id = null)
    {
        if (type == "Kafka")
        {
            using var producer = new ProducerBuilder<Null, string>(new ProducerConfig { BootstrapServers = Kafka }).Build();
            await producer.ProduceAsync(Name, new() { Value = body }, ct);
            return;
        }
        await using var connection = await new ConnectionFactory { Uri = new(Rabbit!) }.CreateConnectionAsync(ct);
        await using var channel = await connection.CreateChannelAsync(new(true, true), ct);
        await channel.BasicPublishAsync("", Name, true, new BasicProperties { MessageId = id }, Encoding.UTF8.GetBytes(body), ct);
    }

    public async Task<(string Body, Dictionary<string, string> Headers)> ReadAsync(CancellationToken ct)
    {
        if (type == "Kafka")
        {
            using var consumer = new ConsumerBuilder<Ignore, string>(new ConsumerConfig { BootstrapServers = Kafka, GroupId = Guid.NewGuid().ToString(), AutoOffsetReset = AutoOffsetReset.Earliest }).Build();
            consumer.Subscribe(Name);
            var result = consumer.Consume(TimeSpan.FromSeconds(20)) ?? throw new TimeoutException("No message arrived");
            consumer.Close();
            return (result.Message.Value, result.Message.Headers.ToDictionary(h => h.Key, h => Encoding.UTF8.GetString(h.GetValueBytes())));
        }
        await using var connection = await new ConnectionFactory { Uri = new(Rabbit!) }.CreateConnectionAsync(ct);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: ct);
        for (var i = 0; i < 200; i++)
        {
            if (await channel.BasicGetAsync(Name, autoAck: true, ct) is { } message)
                return (Encoding.UTF8.GetString(message.Body.Span), (message.BasicProperties.Headers ?? new Dictionary<string, object?>()).Where(h => h.Value is byte[]).ToDictionary(h => h.Key, h => Encoding.UTF8.GetString((byte[])h.Value!)));
            await Task.Delay(100, ct);
        }
        throw new TimeoutException("No message arrived");
    }
}
