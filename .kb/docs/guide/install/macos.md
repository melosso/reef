---
title: macOS
description: Run the Reef archive on Apple silicon or Intel Macs.
---

# macOS

## Choose the archive

Install the [ASP.NET Core 11 runtime](https://get.dot.net/11) and download the archive from [Releases](https://github.com/melosso/reef/releases).

| Processor | Archive |
|---|---|
| Apple silicon | `Reef-<tag>-osx-arm64.tar.gz` |
| Intel | `Reef-<tag>-osx-x64.tar.gz` |

## Start Reef

Extract the archive and create the key in its folder. Back up `.env`.

```sh
(umask 077; set -C; key=$(openssl rand -hex 32) && printf 'ENCRYPTION_KEY=%s\n' "$key" > .env)
```

Start Reef with `./Reef`. Open `http://localhost:8085` and sign in with the credentials in `Reef.db.bootstrap`.

Next: [first workflow](/guide/getting-started) or [configuration](/guide/configuration).
