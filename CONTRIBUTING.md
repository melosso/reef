# Contributing

Use the issue and pull request templates.

## Build

### Prerequisites

* .NET 11 SDK
* Node.js 26+ and npm 10+
* Docker (optional, for container CLI commands)

### Setup

Run the backend and the web UI in two terminals:

1. Backend (`http://localhost:8085`):
   ```shell
   cd Source/Reef
   dotnet run -p:SkipWebBuild=true   # Vite serves the UI in dev
   ```
2. Web UI (`http://localhost:3000`, hot-reload):
   ```shell
   cd Source/Reef.Web
   npm install    # first time only
   npm run dev
   ```

Open http://localhost:3000. If the backend runs on another port, start Vite with `REEF_BACKEND=http://localhost:<port> npm run dev`.

The first start writes the administrator account to `<database path>.bootstrap`. See [Accounts](#accounts) to reset a lost password.

## Local demo

```shell
dotnet run .contrib/SeedWorkflows.cs -- --serve
```
Sign in at http://127.0.0.1:8085 with `admin@reef.local` / `reef-dev-password`.

The first run creates `data/demo` with sample workflows. A later run with `--serve` keeps your data. A run without `--serve` deletes and recreates it. Files and captured mail are in `data/demo/exports`. See [.contrib](.contrib/README.md).

Some runs fail on purpose to demonstrate errors: **UBL 2.1 despatch advice** and one row of **ERP order import**.

The development profiles use the demo database if it exists. Set `DATABASE_PATH=Reef.db` to use the standard database.

## Accounts

These commands work without a running server and read `DATABASE_PATH`:
```shell
Reef.exe accounts list
Reef.exe accounts password <username|email> <password>
Reef.exe accounts create <username> <password> [admin|user]
Reef.exe accounts promote|demote|enable|disable|mfa-reset|delete <username|email>
```

In Docker: `docker compose exec -u app reef dotnet Reef.dll accounts list`.
