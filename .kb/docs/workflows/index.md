---
title: Build workflows
description: Choose how a workflow starts, transform incoming rows and check each execution.
---

# Build workflows

A workflow starts at a trigger. Each connected step receives the previous step’s output. If you’re new to the canvas, [build a task list export](/guide/getting-started) first.

::: cards 2
- [Choose a trigger](/workflows/triggers)
  Start on demand, on a schedule or from a webhook.
- [Work with rows](/workflows/data)
  Rename columns and pass values into SQL.
- [Route and batch rows](/workflows/flow)
  Separate tasks by owner or process ten at a time.
- [Troubleshoot a run](/workflows/executions)
  Find the first unexpected result and decide whether to retry.
:::

## Choose the next step

| Input | Goal | Step |
|---|---|---|
| A database table | Select rows with SQL | [Query](/integrations/databases) |
| An API endpoint | Read JSON | [Fetch](/integrations/http) |
| A CSV file | Read the records inside | [Parse](/integrations/files) |
| Rows with stable IDs | Pass only changes | [Smart Sync](/integrations/databases#export-changes-with-smart-sync) |
| Orders for several customers | Create a file for each customer | [Split](/integrations/files#write-one-file-per-customer) |
