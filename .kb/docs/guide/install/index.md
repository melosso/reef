---
title: Install Reef
description: Choose Docker Compose, a Linux package, a Windows service or a macOS archive.
---

# Install Reef

Choose where to run Reef. For a temporary local trial, use the [Docker demo](/).

::: cards 2
- [Docker Compose](/guide/install/docker)
  Keep your database and credentials across container replacements.
- [Linux](/guide/install/linux)
  Install a systemd service with a Debian or RPM package, or run the standalone archive.
- [Windows Server](/guide/install/windows)
  Install Reef as a Windows service using PowerShell.
- [macOS](/guide/install/macos)
  Run Reef from Terminal on Apple silicon or Intel.
:::

> [!IMPORTANT]
> Keep port 8085 private. To accept external requests, publish only the routes you need through a [reverse proxy](/guide/reverse-proxy).

## After installation

::: cards 2
- [First workflow](/guide/getting-started)
  Find the initial password and test a CSV export.
- [Configuration](/guide/configuration)
  Set paths, configure a proxy and plan backups.
:::
