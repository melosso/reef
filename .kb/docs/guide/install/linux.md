---
title: Linux
description: Install Reef as a systemd service or run the standalone Linux archive.
---

# Linux

The `.deb` and `.rpm` packages on [Releases](https://github.com/melosso/reef/releases) include the .NET runtime. Choose the package for your distribution and processor.

## Install the service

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
sudo cat /opt/reef/Reef.db.bootstrap
```

To upgrade, install the newer package. Removal keeps `.env`, the database, `.core` and `exports` in `/opt/reef`.

## Run without installing

The `linux` archives include the .NET runtime and run without installation. Install the ICU library (`libicu`) and OpenSSL. Extract the archive and run these commands from its folder.

```sh
(umask 077; set -C; key=$(openssl rand -hex 32) && printf 'ENCRYPTION_KEY=%s\n' "$key" > .env)
```

Start Reef with `./Reef`. Open `http://localhost:8085` and use the credentials in `Reef.db.bootstrap` beside the database.

[Build your first workflow](/guide/getting-started) or [configure Reef](/guide/configuration).
