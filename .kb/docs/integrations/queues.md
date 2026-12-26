---
title: Message queues
description: Connect Reef to RabbitMQ or Kafka to receive and send messages.
---

# Message queues

A queue connection works with two steps: the [Message queue trigger](/workflows/triggers) and **Send to queue**. Queues and topics must already exist. Reef does not create them.

## Add a connection

Open **Connections**, select **New connection** and choose the type.

**RabbitMQ** uses an address. Use `amqps://` for an encrypted connection. A virtual host follows the port: `amqp://user:password@host:5672/sales`.

```text
amqp://user:password@localhost:5672/
```

**Kafka** uses settings separated by semicolons.

```text
Servers=localhost:9092;Username=reef;Password=secret;Mechanism=PLAIN;Encryption=true
```

| Setting | Value |
|---|---|
| `Servers` | One or more `host:port` values, separated by commas. Required. |
| `Username`, `Password` | Leave out if the server has no sign-in. |
| `Mechanism` | `PLAIN` (default), `SCRAM-SHA-256` or `SCRAM-SHA-512` |
| `Encryption` | `true` or `false` (default) |

Encrypted connections use the certificates that the machine trusts. Reef has no setting for a private certificate file.

## Send rows

Add **Send to queue** after the step that produces the rows. Each row becomes one JSON message. Choose **All rows in one message** to send a list.

The step waits until the broker confirms each message. Rows that the broker refuses follow the **On error** setting. Messages sent before an error stay sent.

- **Exchange (RabbitMQ)** sends to an exchange. The queue name becomes the routing key.
- **Keep order by column (Kafka)** uses the column value as the message key.

## Limits

- Kafka is not available on Windows ARM.
- Schema Registry formats such as Avro are not supported. Messages are JSON, or text and files through **Whole message**.
