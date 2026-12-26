using System.Data.Common;
using System.Text;
using Confluent.Kafka;
using Reef.Core.Messaging.Contracts;
using Reef.Core.Messaging.Exceptions;
using Reef.Core.Messaging.Models;
using Serilog;

namespace Reef.Core.Messaging;

public sealed class KafkaBroker : IMessageBroker
{
    private const string ContentType = "content-type";
    private const string MessageId = "message-id";
    private const int PublishBatch = 500;
    private static readonly TimeSpan AnswerTime = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan IdleCheck = TimeSpan.FromSeconds(10);
    private static readonly string[] Keys = ["Servers", "Username", "Password", "Mechanism", "Encryption"];
    private static readonly Lazy<bool> Available = new(Loads);

    public string Type => "Kafka";

    public void Validate(string connectionString) => Settings(connectionString);

    public async Task TestAsync(string connectionString, CancellationToken ct)
    {
        string? problem = null;
        using var admin = new AdminClientBuilder(Settings(connectionString)).SetLogHandler(Write).SetErrorHandler((_, e) => problem = e.Reason).Build();
        await Task.Run(() => Metadata(() => admin.GetMetadata(AnswerTime), () => problem), ct);
    }

    public Task ConsumeAsync(string connectionString, MessageSource source, MessageReceiver receiver, CancellationToken ct) => Task.Run(async () =>
    {
        string? problem = null;
        var config = new ConsumerConfig(Settings(connectionString))
        {
            GroupId = source.Group,
            AutoOffsetReset = source.FromStart ? AutoOffsetReset.Earliest : AutoOffsetReset.Latest,
            EnableAutoOffsetStore = false
        };
        using var consumer = new ConsumerBuilder<byte[]?, byte[]?>(config).SetLogHandler(Write).SetErrorHandler((_, e) => problem = e.Reason).Build();
        using var admin = new DependentAdminClientBuilder(consumer.Handle).Build();
        Check();
        consumer.Subscribe(source.Name);
        var checkedAt = Environment.TickCount64;
        receiver.Ready();
        try
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                // Pausing keeps the group membership alive
                if (await receiver.HasRoomAsync(ct))
                    consumer.Resume(consumer.Assignment);
                else
                    consumer.Pause(consumer.Assignment);
                if (consumer.Consume(TimeSpan.FromSeconds(1)) is { } result)
                {
                    await receiver.StoreAsync(Read(result), ct);
                    consumer.StoreOffset(result);
                }
                else if (Environment.TickCount64 - checkedAt > IdleCheck.TotalMilliseconds)
                {
                    // The client does not report a lost connection
                    Check();
                    checkedAt = Environment.TickCount64;
                }
            }
        }
        catch (KafkaException ex)
        {
            throw new MessageBrokerException($"Kafka stopped sending from topic {source.Name}. {ex.Error.Reason}", ex);
        }
        finally
        {
            consumer.Close();
        }

        void Check()
        {
            if (Metadata(() => admin.GetMetadata(source.Name, AnswerTime), () => problem).Topics.Exists(t => t.Topic == source.Name && t.Error.IsError))
                throw new MessageBrokerException($"Topic {source.Name} does not exist or is not readable");
        }
    }, ct);

    public async Task<Dictionary<int, string>> PublishAsync(string connectionString, MessageTarget target, IReadOnlyList<BrokerMessage> messages, CancellationToken ct)
    {
        var config = new ProducerConfig(Settings(connectionString)) { EnableIdempotence = true, MessageTimeoutMs = 30_000 };
        using var producer = new ProducerBuilder<string?, byte[]>(config).SetLogHandler(Write).SetErrorHandler((_, _) => { }).Build();
        var errors = new Dictionary<int, string>();
        foreach (var batch in messages.Index().Chunk(PublishBatch))
            foreach (var (index, error) in await Task.WhenAll(batch.Select(m => SendAsync(m.Index, m.Item))))
                if (error is not null)
                    errors[index] = error;
        return errors;

        async Task<(int, string?)> SendAsync(int index, BrokerMessage message)
        {
            var headers = new Headers();
            foreach (var (name, value) in message.Headers)
                headers.Add(name, Encoding.UTF8.GetBytes(value));
            if (message.ContentType is { } type)
                headers.Add(ContentType, Encoding.UTF8.GetBytes(type));
            if (message.Id is { } id)
                headers.Add(MessageId, Encoding.UTF8.GetBytes(id));
            try
            {
                await producer.ProduceAsync(target.Name, new() { Key = message.Key, Value = message.Body, Headers = headers }, ct);
                return (index, null);
            }
            catch (ProduceException<string?, byte[]> ex)
            {
                return (index, $"Kafka refused the message. {ex.Error.Reason}");
            }
        }
    }

    private static BrokerMessage Read(ConsumeResult<byte[]?, byte[]?> result)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var header in result.Message.Headers)
            headers[header.Key] = Encoding.UTF8.GetString(header.GetValueBytes() ?? []);
        headers.Remove(ContentType, out var contentType);
        headers.Remove(MessageId);
        return new(result.Message.Value ?? [], contentType, headers)
        {
            // The timestamp separates topics that were created again
            Id = $"{result.Topic}/{result.Partition.Value}/{result.Offset.Value}/{result.Message.Timestamp.UnixTimestampMs}",
            Key = result.Message.Key is { } key ? Encoding.UTF8.GetString(key) : null,
            OrderKey = $"{result.Topic}/{result.Partition.Value}",
            Redelivered = true
        };
    }

    private static ClientConfig Settings(string connectionString)
    {
        if (!Available.Value)
            throw new ArgumentException("Kafka is not available on this machine. Run Reef on 64-bit Windows, Linux or macOS");
        DbConnectionStringBuilder settings;
        try
        {
            settings = new() { ConnectionString = connectionString };
        }
        catch (ArgumentException)
        {
            throw new ArgumentException("Enter settings like Servers=localhost:9092;Username=reef;Password=secret");
        }
        // Other client settings can load files and libraries
        if (settings.Keys.Cast<string>().Except(Keys, StringComparer.OrdinalIgnoreCase).FirstOrDefault() is { } unknown)
            throw new ArgumentException($"Remove {unknown}. Allowed settings are {string.Join(", ", Keys)}");
        string Get(string key) => settings.TryGetValue(key, out var value) ? value.ToString()!.Trim() : "";
        if (Get("Servers").Length == 0)
            throw new ArgumentException("Enter at least one server, like Servers=localhost:9092");
        var encrypted = false;
        if (Get("Encryption") is { Length: > 0 } encryption && !bool.TryParse(encryption, out encrypted))
            throw new ArgumentException("Set Encryption to true or false");

        var signsIn = Get("Username").Length > 0;
        var config = new ClientConfig
        {
            BootstrapServers = Get("Servers"),
            ClientId = "Reef",
            SecurityProtocol = (signsIn, encrypted) switch
            {
                (true, true) => SecurityProtocol.SaslSsl,
                (true, false) => SecurityProtocol.SaslPlaintext,
                (false, true) => SecurityProtocol.Ssl,
                _ => SecurityProtocol.Plaintext
            }
        };
        if (signsIn)
        {
            config.SaslUsername = Get("Username");
            config.SaslPassword = Get("Password");
            config.SaslMechanism = Get("Mechanism").ToUpperInvariant() switch
            {
                "" or "PLAIN" => SaslMechanism.Plain,
                "SCRAM-SHA-256" => SaslMechanism.ScramSha256,
                "SCRAM-SHA-512" => SaslMechanism.ScramSha512,
                _ => throw new ArgumentException("Set Mechanism to PLAIN, SCRAM-SHA-256 or SCRAM-SHA-512")
            };
        }
        return config;
    }

    private static Metadata Metadata(Func<Metadata> read, Func<string?> problem)
    {
        try
        {
            return read();
        }
        catch (KafkaException ex)
        {
            throw new MessageBrokerException($"Kafka does not answer. {problem() ?? ex.Error.Reason}", ex);
        }
    }

    // Windows on ARM has no native client
    private static bool Loads()
    {
        try
        {
            return Library.VersionString.Length > 0;
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "The Kafka client did not load");
            return false;
        }
    }

    private static void Write(IClient client, LogMessage message) => Log.Debug("Kafka: {Message}", message.Message);
}
