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

See [Reverse proxies](/guide/reverse-proxy) for trusted addresses, forwarded headers, browser origins and HSTS.

## Browser sessions

**Keep me signed in** starts off. Reef uses a session cookie and expires inactive sessions after `JWT_EXPIRATION_MINUTES` (60 by default). Turning the switch on allows the browser to reopen the session for up to `REMEMBER_ME_DAYS` from sign-in. Refreshing the page does not extend this deadline. The setting applies to password, MFA and single sign-on.

Sign out to revoke the current session on a shared device. Reef holds sessions in memory. Restarting Reef signs out all users.

## System logs

Open **Admin → Logs** to search the latest file or select a time range across retained files. Filter by workflow and severity. Expand an event to inspect its properties and stack trace. **View run** opens the execution. From an execution, administrators can choose **System logs** to see events for that run.

The default file sink writes one JSON event per line to `log/reef-YYYYMMDD.log` with UTC timestamps. Production keeps 14 daily files. Older text logs remain readable. Changing the format does not erase existing log files, which may contain old credentials or query text. Restrict access to the log directory and review older files before sharing them.

## Backup

Back up the database, the `.core` folder and the encryption key together. Stored credentials are unreadable without the key.
