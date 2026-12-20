---
title: Install
description: "Install Reef with Docker or on Windows Server"
---

# Install

> [!IMPORTANT]
> Do not expose Reef to the internet. For external access, publish only the `/api` routes through a reverse proxy. See the [IIS example](https://github.com/melosso/reef/blob/main/web.config.md).

## Docker

Generate the encryption key. Docker Compose reads `.env` at startup:

```bash
if [ -f .env ]; then echo ".env already exists. Aborting."; else echo "ENCRYPTION_KEY=$(openssl rand -base64 48 | tr -d '\n')" > .env; fi
```

Create `docker-compose.yml`:

```yaml
services:
  reef:
    container_name: reef
    image: ghcr.io/melosso/reef:latest
    ports:
      - "8085:8085"
    volumes:
      - reef_core:/app/.core
      - reef_logs:/app/log
      - reef_db:/app/data
      - ./exports:/app/exports
    environment:
      - ENCRYPTION_KEY=${ENCRYPTION_KEY}
      - DATABASE_PATH=/app/data/Reef.db

volumes:
  reef_core:
  reef_logs:
  reef_db:
```

Start the container:

```bash
mkdir -p exports && docker compose up -d
```

## Windows Server

Download `Reef-<tag>-Windows_x64.zip` from [Releases](https://github.com/melosso/reef/releases) and extract it. Open PowerShell as Administrator in the Reef folder.

1. Install the ASP.NET Core 11 runtime:

```powershell
winget install --id Microsoft.DotNet.AspNetCore.11 -e
```

2. Set the encryption key:

```powershell
if ([Environment]::GetEnvironmentVariable("REEF_ENCRYPTION_KEY", "Machine")) { throw "REEF_ENCRYPTION_KEY already exists" }
$bytes = New-Object byte[] 48; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
[Environment]::SetEnvironmentVariable("REEF_ENCRYPTION_KEY", [Convert]::ToBase64String($bytes), "Machine")
```

3. Install and start the service:

```powershell
.\Reef.bat install
.\Reef.bat start
```

Next: [sign in and run a workflow](/guide/getting-started).
