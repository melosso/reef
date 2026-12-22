---
title: Connect an MCP client
description: Connect a chat client to Reef with Streamable HTTP and control which workflows it can see.
---

# Connect an MCP client

::: info Connecting a chat client to Reef?

1. Open **Admin**, select **MCP**, turn on **MCP access enabled** and select **Save settings**.
2. Copy **Server URL** from **Connection**. The address ends in `/mcp`.
3. Under **Clients**, select **New client**. Name the client, turn off **Run and change workflows** and select **Create key**.
4. In your client, choose **Streamable HTTP**, paste the server URL and enter the key as a bearer token.
:::

## Share a test workflow

Under **Workflows**, turn on one workflow with sample data and select **Save settings**. Leave **Share new workflows** off to choose each workflow individually. Shared workflows can expose rows from previous runs.

Ask your client to list available workflows. Check that the result includes the test workflow. If your client displays tool names, look for `list_workflows`.

## Choose permissions

| Goal | Required access |
|---|---|
| Inspect shared workflows and runs | A read-only client key |
| Start a shared workflow | **Run and change workflows** on the client key |
| Edit and test shared drafts | **Run and change workflows** and **Build workflows** on the server |

Only a person can activate a workflow. Revoke a client under **Clients** when it no longer needs access.

::: details The client cannot connect
Check that the client can reach the server URL. A remote client cannot use your computer's localhost address. A disabled MCP endpoint returns `404`. For `401`, check the client key. Clients that support custom headers can send the key in `X-Api-Key` instead of a bearer token.
:::
