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
| `CORS_ORIGIN` | An alias for `ALLOWED_ORIGINS`, comma separated | `http://localhost:8085`, `http://localhost:3000` |
| `REMEMBER_ME_DAYS` | Maximum lifetime in days for Keep me signed in | `7` |
| `HSTS_ENABLED` | Send HSTS over HTTPS outside Development | `true` |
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

Expose only HTTPS at the public proxy and keep Reef’s HTTP port private. Set `KNOWN_PROXIES` or `KNOWN_NETWORKS` to trust the proxy. Have it overwrite `X-Forwarded-Proto` with the original scheme and `X-Forwarded-For` with the client address.

Five failed sign-ins block an account for 15 minutes on the client address they came from. If Reef does not trust the proxy, every client shares the proxy address, and failed attempts by one visitor block that account for everyone.

Reef sends a 30-day HSTS policy for the current host over HTTPS outside Development. Loopback hosts are excluded. Set `HSTS_ENABLED=false` when the proxy sends HSTS. Browsers retain an existing policy until it expires.

## Browser sessions

**Keep me signed in** starts off. Reef uses a session cookie and expires inactive sessions after `JWT_EXPIRATION_MINUTES` (60 by default). Turning the switch on allows the browser to reopen the session for up to `REMEMBER_ME_DAYS` from sign-in. Refreshing the page does not extend this deadline. The setting applies to password, MFA and single sign-on.

Sign out to revoke the current session on a shared device. Reef holds sessions in memory. Restarting Reef signs out all users.

## Backup

Back up the database, the `.core` folder and the encryption key together. Stored credentials are unreadable without the key.
