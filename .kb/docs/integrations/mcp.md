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

Under **Workflows**, turn on one workflow with sample data and select **Save settings**. Clients can read the rows of earlier runs of a shared workflow. **Share new workflows** shares each new workflow automatically.

Ask your client to list the workflows. The result includes the test workflow.

## Choose permissions

| Goal | Required access |
|---|---|
| Inspect shared workflows and runs | A read-only client key |
| Start a shared workflow | **Run and change workflows** on the client key |
| Edit and test shared drafts | **Run and change workflows** and **Build workflows** on the server |

Clients cannot activate a workflow. Revoke a client under **Clients**.

::: details The client cannot connect
A remote client cannot use a `localhost` address. A `404` means MCP access is off. A `401` means the key is wrong. The key is also accepted in the `X-Api-Key` header.
:::
