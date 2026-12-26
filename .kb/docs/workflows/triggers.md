---
title: Triggers
description: Start a workflow manually, on a schedule, with an incoming HTTP request or with a queue message.
---

# Triggers

A trigger starts the steps connected to it. Keep **Manual** connected while you test a second trigger. Both can feed the same **Fetch** step.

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

If manual runs work but scheduled runs never appear in **Executions**, check that the workflow is active and [SCHEDULER_ENABLED](/guide/configuration) is true.

## Receive a webhook

1. Add **Webhook** and connect it to **Map columns**. Map `id` to `task_id`.
2. Save the workflow. Open **Webhook**, select **Create URL** and copy the URL.
3. Activate the workflow. Set the shell variable `WEBHOOK_URL` to the full URL and send a test request.

```sh
curl --fail-with-body "$WEBHOOK_URL" \
  -H 'Content-Type: application/json' \
  --data '[{"id":42}]'
```

Open **Executions** and inspect **Map columns**. Its output should contain `task_id` with the value `42`.

> [!WARNING]
> Anyone with the URL can trigger the workflow. **Replace URL** revokes the old URL immediately. Update every sender when you replace it.

### Save and replay requests

Turn on **Save each request** to keep the body, query and headers of each request, encrypted. The limit is 5 MB. Open a run and select **Request** to view it. **Run again** starts the current workflow with the saved request.

| Setting | Effect |
|---|---|
| **Pass on** | **Body as rows** passes one row per item. **Whole request** passes one row with `body`, `rawBody`, `headers`, `query` and `contentType`. |
| **Answer the sender** | **After the run** returns the result. **Right away** returns status 202 and starts the run in the background. |
| **Header that marks repeats** | Requests with the same value start one run. The default is `Idempotency-Key`. A failed run starts again. The same value with a different body returns status 409. |

Requests that wait for their turn are listed as **Queued** runs. Each new try is a separate run. Reef deletes a saved request together with its run. Login headers, cookies and the signature are never saved.

### Protect a webhook

Select **Add option** in the webhook step:

- **Required fields** refuses requests in which one of the listed fields is empty. Use dots for nested fields: `order.id`.
- **Fields to hide** masks the listed fields in run results and saved requests. Administrators can view the values, and Reef logs each view. The steps receive the real values. Anyone who can edit the workflow can change this list.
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

Each message starts one run. Reef saves a message before it confirms the message to the broker. A message can arrive twice after a crash or a lost connection, so use steps that are safe to repeat, such as **Write** with **Insert or update**.

| Setting | Effect |
|---|---|
| **Times to try** | Runs a failed message again until this number is reached. The default is 3. |
| **Seconds between tries** | The wait before the second try. It doubles after each try, up to one hour. |
| **Send failed messages to** | Copies the message to this queue or topic after the last try, with the headers `x-reef-error`, `x-reef-run` and `x-reef-attempts`. |

A message that Reef cannot read fails once and is not tried again. Failed messages stay in Reef: open the run and select **Run again**.

One trigger runs one message at a time. Kafka messages from one partition run in order, and a message that waits for another try stops later messages of its partition. Reef stops reading at 100 waiting messages and continues when there is room.
