---
title: Configuration
description: "Reef settings, names and backups"
---

# Configuration

Reef reads settings from environment variables and from a `.env` file. Environment variables take precedence.

| Variable | Purpose | Default |
|---|---|---|
| `ENCRYPTION_KEY` | Encrypts stored credentials | Required |
| `DATABASE_PATH` | Path of the Reef database | `Reef.db` |
| `EXPORTS_PATH` | Folder for local output | `exports` |
| `LISTEN_PORT` | HTTP port | `8085` |
| `LOCALHOST_ONLY` | Accepts local requests only | `false` |
| `CORS_ORIGIN` | Browser origins that can call Reef | `http://localhost:8085`, `http://localhost:3000` |
| `KNOWN_PROXIES` | Addresses of trusted reverse proxies | None |
| `KNOWN_NETWORKS` | Trusted proxy networks in CIDR notation | None |
| `HSTS_ENABLED` | Sends HSTS over HTTPS | `true` |
| `JWT_EXPIRATION_MINUTES` | Minutes until an inactive session ends | `60` |
| `REMEMBER_ME_DAYS` | Maximum days for **Keep me signed in** | `7` |
| `SCHEDULER_ENABLED` | Runs scheduled jobs and workflows | `true` |
| `JOBS_MAX_CONCURRENT_JOBS` | Jobs that run at the same time | `10` |
| `JOBS_RETENTION_DAYS` | Days before the cleanup job deletes a run | `90` |

Separate list values with commas. If another application uses the same name, add the prefix `REEF_`: `REEF_DATABASE_PATH`.

## The .env file

Copy `.env.example` to `.env` in the Reef folder. Limit access with `chmod 600 .env` and keep the file out of version control.

## System logs

**Admin → Logs** searches the log files by time, workflow and severity. Reef writes one file per day to the `log` folder and keeps 14. Log files can contain query text: restrict access to the folder.

## Backup

Back up the database, the `.core` folder and the encryption key together. Stored credentials are unreadable without the key.

A **Back up the database** job copies the database to the `backups` folder next to it and keeps the newest 7 copies. The job does not copy `.core` or the key.

## Cleanup

The **Daily cleanup** job deletes old runs and their saved requests. It shrinks the database file if at least 100 MB and a quarter of the file is unused. Requests can wait while the file shrinks.
