---
title: Docker Compose
description: Run Reef locally with persistent volumes and a host folder for exports.
---

# Docker Compose

Requires Docker Compose and OpenSSL. Run the commands in a new folder.

## Create the encryption key

The command creates `.env` and does not overwrite an existing file. Include the key in your [backup](/guide/configuration#backup).

```sh
(umask 077; set -C; key=$(openssl rand -hex 32) && printf 'ENCRYPTION_KEY=%s\n' "$key" > .env)
```

## Configure storage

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

Open `http://localhost:8085` and sign in with these credentials.

After a change in `.env`, run `docker compose up -d` again.

Next: [first workflow](/guide/getting-started) or [configuration](/guide/configuration).
