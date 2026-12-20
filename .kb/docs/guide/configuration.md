---
title: Configuration
description: "Reef settings, names and backups"
---

# Configuration

Settings are read from environment variables and from the `Reef` section in `appsettings.json`. Environment variables take precedence.

| Variable | Purpose | Default |
|---|---|---|
| `ENCRYPTION_KEY` | Encrypts stored credentials | Required |
| `DATABASE_PATH` | Path of the Reef database | `Reef.db` |
| `EXPORTS_PATH` | Folder for local output | `exports` |
| `LISTEN_PORT` | HTTP port | `8085` |
| `LOCALHOST_ONLY` | Accepts local requests only | `false` |
| `CORS_ORIGIN` | An alias for `ALLOWED_ORIGINS`, comma seperated | `http://localhost:8085`, `http://localhost:3000` |
| `KNOWN_PROXIES` | Addresses of trusted reverse proxies | None |
| `KNOWN_NETWORKS` | Trusted proxy networks in CIDR notation | None |
| `SCHEDULER_ENABLED` | Runs scheduled jobs and workflows | `true` |
| `JOBS_MAX_CONCURRENT_JOBS` | Jobs that run at the same time | `10` |

Every other setting follows the same pattern: `Jwt:ExpirationMinutes` is `JWT_EXPIRATION_MINUTES`. Lists are comma separated. A `REEF_` prefix takes precedence over the short name.

## The .env file

Reef reads `.env` from its own folder, or from the folder it is started in. Copy `.env.example` to `.env` to begin. Environment variables take precedence over the file.

Keep `.env` out of version control and limit access with `chmod 600 .env`. Workflows cannot read `.env` files or the `.core` folder as a source.

## Reverse proxy

Set `CORS_ORIGIN` to the public URL, like `https://reef.example.com`. If the URL is missing, sign-in fails with `Invalid request origin`.

Set `KNOWN_PROXIES` or `KNOWN_NETWORKS` to read the client address from `X-Forwarded-For`. Reef ignores the header from other senders.

## Backup

Back up the database, the `.core` folder and the encryption key together. Stored credentials are unreadable without the key.
