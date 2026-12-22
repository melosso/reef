---
title: Migrations
description: "Move a Reef v0.5.2 database to workflows"
---

# Migrations

<div class="tip custom-block">

TL;DR: stop v0.5.2, back up, run `migrate`, set `DATABASE_PATH` to the migrated database and start the later release. Check Smart Sync before you activate workflows.

</div>

## From v0.5.2

Later releases replace profiles with workflows and do not start on a v0.5.2 database. The `migrate` command converts it into a new database and leaves the original unchanged.

1. In v0.5.2, approve, skip or reject all waiting emails. Wait until approved mail is sent.
2. Stop Reef, for example with `docker compose stop reef`, and [back up](/guide/configuration#backup) the installation.
3. [Install](/guide/install) the later release over it, but do not start it yet. Set `DATABASE_PATH` to the path for the migrated database, such as `/app/data/Reef.new.db`. Keep the same `.core` folder or volume and `ENCRYPTION_KEY`.
4. Check the database. The command reports the first problem, or `Dry run passed`.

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

5. Run the same command without `--dry-run`.
6. Start the later release, for example with `docker compose up -d reef`. This replaces the v0.5.2 container.
7. Open each workflow in the editor, click its Smart Sync step and choose **Check rows** in the side panel. Rows that were already sent must count as unchanged.
8. Activate the workflows you need. All of them start inactive.

::: warning
Workflows without Smart Sync send every row on each run. Do not return to v0.5.2 after the later release sends mail, because v0.5.2 can send it again.
:::

Profile and job run history stays in the original database.
