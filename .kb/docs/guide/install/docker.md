---
title: Docker Compose
description: Run Reef locally with persistent volumes and a host folder for exports.
---

# Docker Compose

Use a new folder for the installation. You need Docker Compose and OpenSSL.

## Create the encryption key

Generate a private `.env` file. The command refuses to overwrite an existing file. Keep a backup of this key with your [Reef data](/guide/configuration#backup).

```sh
(umask 077; set -C; key=$(openssl rand -hex 32) && printf 'ENCRYPTION_KEY=%s\n' "$key" > .env)
```

## Configure storage

Save the following file in the same folder as `.env`.

```yaml [docker-compose.yml]
services:
  reef:
    container_name: reef
    image: ghcr.io/melosso/reef:latest
    ports:
      - "127.0.0.1:8085:8085"
    volumes:
      - reef_core:/app/.core
      - reef_logs:/app/log
      - reef_db:/app/data
      - ./exports:/app/exports
    env_file: .env
    environment:
      - DATABASE_PATH=/app/data/Reef.db

volumes:
  reef_core:
  reef_logs:
  reef_db:
```

## Start Reef

```bash
mkdir -p exports && docker compose up -d
docker compose exec reef cat /app/data/Reef.db.bootstrap
```


Open `http://localhost:8085` and use the initial credentials from the bootstrap file. Files written to **Local Exports** appear in the `exports` folder next to `docker-compose.yml`.

::: details Changed a setting in .env?
Run `docker compose up -d` again to recreate the container with the new environment. Keep the same encryption key and volumes.
:::

[Build your first workflow](/guide/getting-started) or [configure Reef](/guide/configuration).
