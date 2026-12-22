---
title: List and run workflows
description: Authenticate to the Reef API, find a workflow ID and inspect its execution history.
---

# List and run workflows

Use the Reef API to start a saved workflow from another application. To send rows with the request, use a [webhook](/workflows/triggers).

::: info Connecting a script to Reef?

1. Open **API keys** in **Admin** and create a read-only key.
2. Set `REEF_API_KEY` in your shell to the key.
3. Send it in the `X-Api-Key` header. For a chat client, follow [Connect an MCP client](/integrations/mcp).
:::

## Find a workflow

Point `REEF_URL` at your instance and request the workflow list.

```sh
REEF_URL=http://localhost:8085
curl --fail-with-body -H "X-Api-Key: $REEF_API_KEY" \
  "$REEF_URL/api/workflows"
```

Find the test workflow by name. Copy its public `id` into the shell variable `WORKFLOW_ID`.

## Start a manual run

Use a key with write access for this request. Choose a test workflow with a **Manual** trigger. The request runs the saved steps, including deliveries.

```sh
curl --fail-with-body -X POST -H "X-Api-Key: $REEF_API_KEY" \
  "$REEF_URL/api/workflows/$WORKFLOW_ID/run"
```

Inspect the returned run for step failures. Check [Executions](/workflows/executions) before repeating a request that timed out.

## Inspect workflows and runs

Use the same header for each GET request. Replace each placeholder with the corresponding public ID.

| Path | Result |
|---|---|
| `/api/workflows/{id}` | Saved workflow definition |
| `/api/workflows/catalog` | Available steps and their settings |
| `/api/workflows/{id}/executions` | Up to 50 recent runs for that workflow |
| `/api/workflow-executions/{executionId}` | Details of one run |

For a `401`, check the key and the `X-Api-Key` header. If listing succeeds but starting a run returns `403`, check write access.
