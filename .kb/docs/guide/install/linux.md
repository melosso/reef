---
title: Linux
description: Install Reef as a systemd service with the install script or a package, or run the standalone archive.
---

# Linux

The install script, the packages and the archives include the .NET runtime. They support x64 and arm64.

## Install with the script

Reef needs the ICU library. Install it first:

::: code-group
```bash [Debian or Ubuntu]
sudo apt install libicu-dev
```
```bash [Fedora or RHEL]
sudo dnf install libicu
```
:::

Install Reef in `/opt/reef` and start the service:

```bash
curl -fsSL https://raw.githubusercontent.com/melosso/reef/main/Scripts/install.sh | sudo bash
sudo reef service
```

The script creates `ENCRYPTION_KEY` in `/opt/reef/.env`. Back up this file: Reef cannot read stored secrets without it.

Read the first credentials and sign in at `http://localhost:8085`:

```bash
sudo reef login
```

To try Reef without a service, run the script without `sudo`. It installs Reef in `~/.reef`. Start it with `reef`.

### Manage Reef

| Command | Result |
|---|---|
| `sudo reef status` | Shows if Reef runs, the version and the address |
| `sudo reef logs` | Follows the logs |
| `sudo reef restart` | Restarts the service. `start` and `stop` also work |
| `sudo reef accounts` | Manages accounts |
| `reef help` | Lists all commands |

### Update

```bash
sudo reef update
```

Reef stops during the update. The script first makes a backup. If the new version does not start, the script puts back the old version and its database.

### Back up and restore

```bash
sudo reef backup
```

The backup contains the database, `.core`, `.env` and `appsettings.json`. It does not contain `exports`. Reef stops for a moment and starts again.

Backups are in `/opt/reef/backups`. Copy them to another machine and delete the ones you no longer need.

> [!WARNING]
> A restore replaces the current database, keys and settings.

```bash
sudo reef stop
sudo reef restore /opt/reef/backups/FILE
sudo reef start
```

### Remove Reef

```bash
sudo reef uninstall
```

Your data stays in `/opt/reef`. To also delete the database, keys, backups and exports, add `--purge`.

### Change the installation

Set these variables for the script, for example `curl ... | sudo REEF_VERSION=v0.9.0 bash`.

| Variable | Sets | Default with `sudo` | Default without `sudo` |
|---|---|---|---|
| `REEF_VERSION` | The release to install | Latest | Latest |
| `REEF_DIR` | The Reef folder | `/opt/reef` | `~/.reef` |
| `REEF_BIN` | The folder of the `reef` command | `/usr/local/bin` | `~/.local/bin` |

## Install a package

Download the `.deb` or `.rpm` package from [Releases](https://github.com/melosso/reef/releases).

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

To upgrade, install the newer package. The install script does not update a package. Removal keeps `.env`, the database, `.core` and `exports` in `/opt/reef`.

## Run without installing

The `linux` archives require `libicu` and OpenSSL. Extract the archive and create the key in its folder:

```sh
(umask 077; set -C; key=$(openssl rand -hex 32) && printf 'ENCRYPTION_KEY=%s\n' "$key" > .env)
```

Start Reef with `./Reef`. Open `http://localhost:8085` and sign in with the credentials in `Reef.db.bootstrap`.

Next: [first workflow](/guide/getting-started) or [configuration](/guide/configuration).
