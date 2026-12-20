---
title: First workflow
description: "Sign in to Reef and run the first workflow"
---

# First workflow

## Sign in

Open `http://localhost:8085`. The first start creates the account `admin-<random>@reef.local` and writes a one-time password to the log:

- Docker: `docker compose logs reef`
- Linux: `sudo journalctl -u reef`
- Windows: the `log` folder

Reef requires a new password at the first sign-in.

## Run a workflow

1. In **Connections**, add a database and test it.
2. In **Workflows**, create a workflow. It starts with a manual trigger.
3. Add a **Query** step, select the connection and enter the SQL.
4. Add a **Destination** step for the output file.
5. Save, then select **Run workflow**. Each step displays its rows or its error.

To run the workflow automatically, add a **Schedule** or **Webhook** trigger and set the workflow to **Active**.
