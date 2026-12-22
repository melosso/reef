---
title: macOS
description: Run the Reef archive on Apple silicon or Intel Macs.
---

# macOS

## Choose the archive

Install the [ASP.NET Core 11 runtime](https://get.dot.net/11) for your Mac. Download the matching archive from [Releases](https://github.com/melosso/reef/releases).

| Processor | Archive |
|---|---|
| Apple silicon | `Reef-<tag>-osx-arm64.tar.gz` |
| Intel | `Reef-<tag>-osx-x64.tar.gz` |

## Start Reef

Extract the archive into a new folder. Open Terminal in that folder and generate a key with OpenSSL. Keep the resulting `.env` file for future runs.

```sh
(umask 077; set -C; key=$(openssl rand -hex 32) && printf 'ENCRYPTION_KEY=%s\n' "$key" > .env)
```

Run `./Reef` and keep Terminal open. Visit `http://localhost:8085` and sign in with the credentials in `Reef.db.bootstrap` beside the database. Press **Control+C** to stop Reef.

[Build your first workflow](/guide/getting-started) or [configure Reef](/guide/configuration).
