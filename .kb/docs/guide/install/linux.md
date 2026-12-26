---
title: Linux
description: Install Reef as a systemd service or run the standalone Linux archive.
---

# Linux

The `.deb` and `.rpm` packages on [Releases](https://github.com/melosso/reef/releases) include the .NET runtime.

## Install the service

::: code-group
```bash [Debian or Ubuntu]
sudo apt install ./reef_VERSION_amd64.deb
```
```bash [Fedora or RHEL]
sudo dnf install ./reef-VERSION-1.x86_64.rpm
```
:::

The first install creates `ENCRYPTION_KEY` in `/opt/reef/.env`. Back up this file. Start the service and read the credentials:

```bash
sudo systemctl enable --now reef
sudo cat /opt/reef/Reef.db.bootstrap
```

To upgrade, install the newer package. Removal keeps `.env`, the database, `.core` and `exports` in `/opt/reef`.

## Run without installing

The `linux` archives require `libicu` and OpenSSL. Extract the archive and create the key in its folder:

```sh
(umask 077; set -C; key=$(openssl rand -hex 32) && printf 'ENCRYPTION_KEY=%s\n' "$key" > .env)
```

Start Reef with `./Reef`. Open `http://localhost:8085` and sign in with the credentials in `Reef.db.bootstrap`.

Next: [first workflow](/guide/getting-started) or [configuration](/guide/configuration).
