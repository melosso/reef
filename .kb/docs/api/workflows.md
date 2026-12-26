---
title: List and run workflows
description: Authenticate to the Reef API, find a workflow ID and inspect its execution history.
---

# List and run workflows

The API starts a saved workflow from another application. To send rows with the request, use a [webhook](/workflows/triggers#receive-a-webhook).

## Create a key

Create an API key under **Admin → API keys**. Reading requires a read-only key. Starting a run requires write access.

```sh
REEF_URL=http://localhost:8085
REEF_API_KEY=your-key
```

## Find a workflow

```sh
curl --fail-with-body -H "X-Api-Key: $REEF_API_KEY" \
  "$REEF_URL/api/workflows"
```

Copy the `id` of the workflow to `WORKFLOW_ID`.

## Start a run

The workflow requires a **Manual** trigger. The request runs all steps, including deliveries, and returns the run.

```sh
curl --fail-with-body -X POST -H "X-Api-Key: $REEF_API_KEY" \
  "$REEF_URL/api/workflows/$WORKFLOW_ID/run"
```

If the request times out, check [Executions](/workflows/executions) before you repeat it.

## Read workflows and runs

| Path | Result |
|---|---|
| `/api/workflows/{id}` | Workflow definition |
| `/api/workflows/catalog` | Available steps and their settings |
| `/api/workflows/{id}/executions` | Up to 50 recent runs of the workflow |
| `/api/workflow-executions/{executionId}` | Details of one run |

A `401` means the key is missing or wrong. A `403` means the key has no write access.
