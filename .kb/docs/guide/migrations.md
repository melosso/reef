---
title: Migrations
description: "Check a Reef v0.5.2 database offline"
---

# Migrations

## From v0.5.2

Releases up to v0.5.2 use profiles. Later releases use workflows and do not start on a profile database. Keep v0.5.2 in production: the `migrate` command supports a dry run only.

To try a later release, use a separate installation with an empty database.

### Check the database

1. Stop Reef and all other writers.
2. [Back up](/guide/configuration#backup) the installation, including the v0.5.2 binary.
3. Set the original `ENCRYPTION_KEY`.
4. Run the command from the later release:

::: code-group
```sh [Docker]
docker run --rm --volumes-from reef \
  -e ENCRYPTION_KEY="$ENCRYPTION_KEY" \
  ghcr.io/melosso/reef:latest dotnet Reef.dll migrate \
  --from data/Reef.db --to data/Reef.new.db \
  --keys .core --dry-run
```
```powershell [Windows icon:windows]
.\Reef.exe migrate --from C:\Reef\Reef.db --to C:\Reef\Reef.new.db --dry-run
```
:::

In Docker, `reef` is the v0.5.2 container, stopped with `docker compose stop`. On Windows, `C:\Reef` is the v0.5.2 folder.

The command reads a private copy, checks the schema, references and encrypted settings, and builds workflow previews. It writes no target database.

- `--to`: the folder must exist, the file must not exist.
- `--keys`: the folder that contains `recovery.baklz4`. The default is `.core` next to the source.

Exit code `0` means that the check passed. Exit code `1` reports the first blocker.

### Manual review

These items have no automatic conversion:

- Jobs with ambiguous profile links
- Webhooks that target jobs
- Separate legacy schedules
- Unsupported profile settings

Restart v0.5.2 after the check. A passed check does not certify a production upgrade.
