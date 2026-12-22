---
title: Triggers
description: Start a workflow manually, on a schedule or with an incoming HTTP request.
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
