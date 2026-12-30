---
title: How Reef works
description: "The six words you need to use Reef"
---

# How Reef works

Reef moves data between systems. A workflow is a set of connected steps that run in order.

![A workflow with three connected steps: Manual, Fetch and Destination. Fetch passes 200 rows to Destination.](/images/workflow.webp)

| Word | Meaning |
|---|---|
| **Workflow** | All connected steps, from start to result |
| **Trigger** | What starts the workflow: you, a schedule, a webhook or a queue message |
| **Step** | One task, such as reading a table, changing columns or sending an email |
| **Connection** | A database that Reef can read and write, saved once for all workflows |
| **Destination** | A place Reef can deliver to, such as a folder, an SFTP server or a mail server |
| **Run** | One execution of the workflow, with the rows and the result of each step |

## Rows move from step to step

Each step receives the rows of the previous step and passes rows on. After a run, **Input** and **Output** on a step list those rows.

## Where the steps are

| Group | Use it to |
|---|---|
| **Triggers** | Start the workflow |
| **Sources** | Read from a database, an API or files |
| **Transform** | Change rows with settings or JavaScript, or select new and changed rows |
| **Flow** | Choose a path, repeat, wait or ask for approval |
| **Deliver** | Save a file, send an email or a message, or write to a database |
| **Hooks** | Run a SQL command or a stored procedure |

## When something goes wrong

Most steps stop the run if they fail. The error is on the failed step under **Executions**. **On error** in the step settings changes this. See [Executions and errors](/workflows/executions).
