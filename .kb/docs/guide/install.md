---
title: Install
description: "Install Reef with Docker, on Linux or on Windows Server"
---

# Install

> [!IMPORTANT]
> Do not expose Reef to the internet. For external access, publish only the routes you need through a reverse proxy. See [IIS reverse proxy](/guide/iis).

## Docker

Generate the encryption key. Docker Compose passes every setting in `.env` to Reef:

```bash
if [ -f .env ]; then echo ".env already exists. Aborting."; else echo "ENCRYPTION_KEY=$(openssl rand -base64 48 | tr -d '\n')" > .env && chmod 600 .env; fi
```

Save the following file in the same folder as `.env`.

```yaml [docker-compose.yml]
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
    env_file: .env
    environment:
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

## Linux

The `.deb` and `.rpm` packages on [Releases](https://github.com/melosso/reef/releases) include the .NET runtime. Install the package for your distribution and architecture:

Replace the example filename with the package you downloaded.

::: code-group
```bash [Debian or Ubuntu]
sudo apt install ./reef_VERSION_amd64.deb
```
```bash [Fedora or RHEL]
sudo dnf install ./reef-VERSION-1.x86_64.rpm
```
:::

The first install generates `ENCRYPTION_KEY` in `/opt/reef/.env`. Back up this file. Then start the service:

```bash
sudo systemctl enable --now reef
```

To upgrade, install the newer package. Removal keeps `.env`, the database, `.core` and `exports` in `/opt/reef`.

The `linux` archives include the .NET runtime and run without installation. Set `ENCRYPTION_KEY` in a `.env` file next to `Reef`, then run `./Reef`. Reef requires the ICU library (`libicu`).

The `osx` archives require the [ASP.NET Core 11 runtime](https://get.dot.net/11).

## Windows Server

Download `Reef-<tag>-win-x64.zip` from [Releases](https://github.com/melosso/reef/releases) and extract it. Open PowerShell as Administrator in the Reef folder.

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

## After installation

::: cards 2
- [First workflow](/guide/getting-started)
  Find the initial password and test a CSV export.
- [Configuration](/guide/configuration)
  Set paths, configure a proxy and plan backups.
:::
