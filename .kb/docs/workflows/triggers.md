---
title: Triggers
description: Start a workflow manually, on a schedule, with an incoming HTTP request or with a queue message.
---

# Triggers

A trigger starts the steps connected to it. A workflow can have more than one trigger.

## Run on demand

Select **Save**, then **Run workflow**. A **Manual** trigger also lets [another application start the workflow](/api/workflows).

## Set a schedule

1. Select **Add step**, then **Schedule**.
2. Under **Repeat**, choose **Interval** for a fixed number of minutes or **Cron expression** for calendar times.
3. Set **Connect to** to the first step you want to run.
4. Save the workflow and switch it to **Active**.

| Cron expression | Run time in UTC |
|---|---|
| `*/15 * * * *` | Every 15 minutes |
| `0 6 * * 1-5` | Weekdays at 06:00 |
| `0 6 1 * *` | First day of each month at 06:00 |

Schedules require an active workflow and `SCHEDULER_ENABLED=true`, the default.

## Receive a webhook

1. Add **Webhook** and connect it to the first step.
2. Save the workflow. Open **Webhook**, select **Create URL** and copy the URL.
3. Switch the workflow to **Active** and send a test request.

```sh
curl --fail-with-body "$WEBHOOK_URL" \
  -H 'Content-Type: application/json' \
  --data '[{"id":42}]'
```

> [!WARNING]
> Anyone with the URL can start the workflow. **Replace URL** revokes the old URL immediately.

### Save and replay requests

**Save each request** stores the body, query and headers, encrypted, up to 5 MB. **Request** in a run displays them. **Run again** uses the saved request.

| Setting | Effect |
|---|---|
| **Output** | **Body as rows** returns one row per item. **Whole request** returns one row with `body`, `rawBody`, `headers`, `query` and `contentType`. |
| **Response timing** | **After the run** returns the result. **Immediately** returns status 202 and starts the run in the background. |
| **Idempotency header** | Requests with the same value start one run. The default is `Idempotency-Key`. A failed run starts again. The same value with a different body returns status 409. |

Waiting requests are listed as **Queued** runs. Reef deletes a saved request together with its run. Login headers, cookies and signatures are never saved.

### Protect a webhook

Select **Add option** in the webhook step:

- **Required fields** refuses requests in which one of the listed fields is empty. Use dots for nested fields: `order.id`.
- **Fields to hide** masks the listed fields in run results and saved requests. Steps receive the real values. Administrators can view them, and Reef logs each view. Anyone who can edit the workflow can change this list.
- **Check the signature** requires an HMAC SHA-256 signature of the body, in hex or base64. With a **Time header**, the sender signs `<time>.<body>` and Reef refuses requests older than 5 minutes.
- **Calls allowed per hour** limits the number of requests. The default is 100.

### Check the answer

| Status | Meaning |
|---|---|
| 200 | The run finished. |
| 202 | The run is waiting, or continues in the background. |
| 400 | The body is not valid or a required field is empty. |
| 401 | The signature is missing, wrong or expired. |
| 403 | The workflow is not active. |
| 409 | The repeat value was used before with a different body. |
| 413 | The body is too large. |
| 429 | The webhook reached its hourly limit. |
| 500 | The run failed. |

**Refused requests** in the webhook step lists the last 20 refusals since Reef started.

## Read a message queue

1. Add a [RabbitMQ or Kafka connection](/integrations/queues).
2. Select **Add step**, then **Message queue**. Choose the connection and enter the queue or topic.
3. Save the workflow and switch it to **Active**. The step shows **Listening** within a few seconds.

Each message starts one run. After a crash or a lost connection, a message can arrive twice. Use steps that are safe to repeat, such as **Write** with **Insert or update**.

| Setting | Effect |
|---|---|
| **Maximum attempts** | The number of attempts per message, including the first. The default is 3. |
| **Retry delay in seconds** | The delay before the second attempt. It doubles after each attempt, up to one hour. |
| **Send failed messages to** | Copies the message to this queue or topic after the last attempt, with the headers `x-reef-error`, `x-reef-run` and `x-reef-attempts`. |

Failed messages stay in Reef. Open the run and select **Run again**. A message that Reef cannot read is not retried.

Each trigger runs one message at a time. Kafka messages of one partition run in order: a message that waits for another try blocks the later ones. Reef stops reading at 100 waiting messages.
