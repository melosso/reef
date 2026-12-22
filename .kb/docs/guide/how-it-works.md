---
title: How Reef works
description: "The six words you need to use Reef"
---

# How Reef works

Reef moves data from one system to another. You connect steps on a canvas, and Reef runs them in order.

![A workflow with three connected steps: Manual, Fetch and Destination. Fetch passes 200 rows to Destination.](/images/workflow.webp)

| Word | Meaning |
|---|---|
| **Workflow** | All connected steps, from start to result |
| **Trigger** | What starts the workflow: you, a schedule or a webhook, which is a web address another system calls |
| **Step** | One task, such as reading a table, changing columns or sending an email |
| **Connection** | A database that Reef can read and write, saved once for all workflows |
| **Destination** | A place Reef can deliver to, such as a folder, an SFTP server or a mail server |
| **Run** | One execution of the workflow, with the rows and the result of each step |

## Rows move from step to step

Each step receives rows from the step before it, does its task and passes rows on. Select a step after a run to see what came in under **Input** and what went out under **Output**.

## Where the steps are

The step menu is sorted by task:

| Group | Use it to |
|---|---|
| **Triggers** | Start the workflow |
| **Sources** | Read from a database, an API or files |
| **Transform** | Change rows, or pass only new and changed ones |
| **Flow** | Choose a path, repeat, wait or ask for approval |
| **Deliver** | Save a file, send an email or write to a database |
| **Hooks** | Run a command |

## When something goes wrong

Most steps stop the run when they fail. Open the run under **Executions** and select the failed step to read the error. To go on after an error, change **On error** in the settings of that step.

[Build your first workflow](/guide/getting-started) or [trace a failed run](/workflows/executions).
