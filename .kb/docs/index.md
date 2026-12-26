---
title: Reef documentation
description: Build, run and troubleshoot workflows that connect databases, files and APIs.
---

# Reef documentation

Reef connects databases, files and APIs on a workflow canvas.

::: tip Want to try Reef locally?

```sh
docker run --rm --name reef-demo -p 127.0.0.1:8085:8085 -e DATABASE_PATH=/app/data/Reef.db -e ENCRYPTION_KEY="$(openssl rand -hex 32)" ghcr.io/melosso/reef:latest
```

Requires Docker and OpenSSL. Read the credentials with `docker exec reef-demo cat /app/data/Reef.db.bootstrap` and sign in at `http://localhost:8085`.

Stopping the demo removes its data. [Docker Compose](/guide/install/docker) keeps it.
:::

## Get started

::: cards 2
- [Install Reef](/guide/install)
  Set up Docker Compose, Linux, Windows Server or macOS.
- [Build your first workflow](/guide/getting-started)
  Fetch 200 tasks, inspect the rows and save a CSV.
- [How Reef works](/guide/how-it-works)
  Triggers, steps, connections and destinations.
- [Build workflows](/workflows)
  Choose a schedule, map fields and route rows.
:::

## Connect your systems

::: cards 2
- [Browse integrations](/integrations)
  Read a database, fetch an API response or parse a file.
- [Connect a chat client](/integrations/mcp)
  Share selected workflows through MCP.
- [Use the Reef API](/api/workflows)
  Start a workflow from another app.
- [Troubleshoot a run](/workflows/executions)
  Find missing rows and failed steps.
:::

## Host Reef

[Configuration and backups](/guide/configuration), [reverse proxies](/guide/reverse-proxy) and [migrations](/guide/migrations).
