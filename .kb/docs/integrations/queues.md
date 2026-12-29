---
title: Message queues
description: Connect Reef to RabbitMQ or Kafka to receive and send messages.
---

# Message queues

The [Message queue trigger](/workflows/triggers#read-a-message-queue) receives messages and **Send to queue** sends them. Reef does not create queues or topics.

## Add a connection

Open **Connections**, select **New connection** and choose the type.

**RabbitMQ** uses an address. `amqps://` encrypts the connection. A virtual host follows the port: `amqp://user:password@host:5672/sales`.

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

Encrypted connections use the certificates that the machine trusts.

## Send rows

Add **Send to queue** after the step that produces the rows. Each row becomes one JSON message. Choose **All rows in one message** to send a list.

Refused messages follow the **On error** setting. Messages sent before an error cannot be recalled.

- **Exchange (RabbitMQ)** sends to an exchange. The queue name becomes the routing key.
- **Keep order by column (Kafka)** uses the column value as the message key.

## Limits

- Kafka is not available on Windows ARM.
- Avro and other Schema Registry formats are not supported.
