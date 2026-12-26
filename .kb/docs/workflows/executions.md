---
title: Executions and errors
description: Trace missing rows, handle step failures and check deliveries before retrying.
---

# Executions and errors

Open **Executions** and choose the run by workflow and start time. Select the failed step to read its error. For a successful run with missing data, start at the destination and work backwards.

## Trace a missing row

1. Find a record by its ID in the destination's **Input**.
2. If the record is missing, check the previous step's **Output**. Follow the connection back until you find the record.
3. Compare **Input** and **Output** on the step where it disappeared.

| Observation | What to check |
|---|---|
| Fetch returns exactly one page | Check [pagination](/integrations/http) and the maximum page count. |
| A column disappears | Check the target names and unmapped columns in [Map columns](/workflows/data). |
| Smart Sync returns zero rows | Compare the input with the last successful run. Unchanged rows stop here. |
| Only some rows reach a destination | Inspect the other [branch](/workflows/flow) and its condition. |

## Decide what happens on failure

Open the step settings and check **On error**. Stop the workflow when incomplete output would cause problems. Where available, **Continue (using error output)** lets you connect a separate step to handle failures. Test that branch with a known bad record before scheduling the workflow.

## Retry a run

> [!WARNING]
> A retry starts the current saved workflow from the original trigger. Earlier steps run again. Check for files, messages and database writes that already succeeded.

::: details Why can’t I retry this run?
If the original trigger was removed, start a new run from an available trigger. A [webhook](/workflows/triggers) run needs a saved request. Turn on **Save each request** in the webhook step, then resend the request from the sender.
:::
