---
title: Build workflows
description: Choose how a workflow starts, transform incoming rows and check each execution.
---

# Build workflows

New to Reef? Build your [first workflow](/guide/getting-started).

::: cards 2
- [Choose a trigger](/workflows/triggers)
  Start on demand, on a schedule, from a webhook or a queue.
- [Work with rows](/workflows/data)
  Rename columns, use values in SQL and change rows with JavaScript.
- [Route and batch rows](/workflows/flow)
  Separate tasks by owner or process ten at a time.
- [Troubleshoot a run](/workflows/executions)
  Read errors, find missing rows and run again.
:::

## Choose the next step

| Input | Goal | Step |
|---|---|---|
| A database table | Select rows with SQL | [Query](/integrations/databases) |
| An API endpoint | Read JSON | [Fetch](/integrations/http) |
| A CSV file | Read the records inside | [Parse](/integrations/files) |
| Rows that need totals, grouping or comparison | Change them with JavaScript | [Code](/workflows/data#change-rows-with-javascript) |
| Rows with stable IDs | Select changed rows | [Smart Sync](/integrations/databases#export-changes-with-smart-sync) |
| Orders for several customers | Create a file for each customer | [Split](/integrations/files#write-one-file-per-customer) |
