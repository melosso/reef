---
title: Migrations
description: "Replace script steps and move a Reef v0.5.2 database to workflows"
---

# Migrations

## Script steps

**Run command** no longer has the option **Script**. It runs SQL only. A step that still uses **Script** fails in a run, and saving the workflow shows `Runs has an unknown value`.

1. Before the upgrade, find each **Run command** step with **Script** and save its script.
2. After the upgrade, replace the step with [Code](/workflows/data#change-rows-with-javascript) to change rows, or with [Fetch](/integrations/http) to call an API. Python, PowerShell and shell scripts do not run in **Code**: write them again in JavaScript.
3. If MCP clients add or change **Code** steps, turn on **Build with Code** under **Admin**, **MCP**. It is off after the upgrade.

## From v0.5.2

Later releases use workflows in place of profiles and do not start on a v0.5.2 database. The `migrate` command converts it into a new database. The original stays unchanged and keeps the run history.

1. In v0.5.2, remove the script from the pre-processing and post-processing of each profile. The migration stops at a profile that has one.
2. Approve, skip or reject all waiting emails. Wait until approved mail is sent.
3. Stop Reef, for example with `docker compose stop reef`, and [back up](/guide/configuration#backup) the installation.
4. [Install](/guide/install) the later release over it, but do not start it yet. Set `DATABASE_PATH` to the path for the migrated database, such as `/app/data/Reef.new.db`. Keep the same `.core` folder or volume and `ENCRYPTION_KEY`.
5. Check the database. The command reports the first problem, or `Dry run passed`.

::: code-group
```sh [Docker Compose]
docker compose run --rm reef dotnet Reef.dll migrate \
  --from data/Reef.db --to data/Reef.new.db \
  --keys .core --dry-run
```
```powershell [Windows icon:windows]
.\Reef.exe migrate --from C:\Reef\Reef.db --to C:\Reef\Reef.new.db --dry-run
```
:::

6. Run the same command without `--dry-run`.
7. Start the later release, for example with `docker compose up -d reef`. This replaces the v0.5.2 container.
8. Open each workflow in the editor, click its Smart Sync step and choose **Check rows** in the side panel. Rows that were already sent must count as unchanged.
9. Activate the workflows you need. All of them start inactive.

::: warning
Workflows without Smart Sync send every row on each run. Do not return to v0.5.2 after the later release sends mail, because v0.5.2 can send it again.
:::
