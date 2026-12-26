---
title: Executions and errors
description: Find missing rows, read step errors and run a workflow again.
---

# Executions and errors

**Executions** lists all runs. Open a run and select the failed step to read its error.

## Trace a missing row

Start at the destination and go back step by step until the row is in **Input** and missing from **Output**.

| Problem | Check |
|---|---|
| Fetch returns one page | [Pagination](/integrations/http#read-more-than-one-page) and **Max pages** |
| A column is missing | The target names in [Map columns](/workflows/data) |
| Smart Sync returns no rows | Unchanged rows stop here |
| Some rows do not arrive | The other [branch](/workflows/flow) and its condition |

## Decide what happens on failure

**On error** in the step settings stops the run or continues it. **Continue (using error output)** sends failed rows to a separate step.

## Retry a run

> [!WARNING]
> **Run again** starts the current workflow from its trigger. All steps run again, including deliveries that succeeded.

A [webhook](/workflows/triggers#save-and-replay-requests) run requires a saved request.
