# Contributing

Thank you for considering to helping out. We'd suggest to follow the steps below to get your local environment running; then submit a pull request to contribute. If you're more into planning features, please help me along planning features or joining discussions in (open) issues.

## Build

There are some trivial steps here:

### Prerequisites

* .NET 11 SDK
* Node.js 26+ and npm 10+
* Docker (optional, for container CLI commands)

### Setup

Run backend and web UI in two terminals:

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

Open http://localhost:3000. Vite forwards /api and /health to 8085. If the backend runs on another port, start Vite with `REEF_BACKEND=http://localhost:<port> npm run dev`.

First boot creates `admin-<random>@reef.local` with a one-time password (stored in `<database path>.bootstrap` until the first password change). See [Accounts](#accounts) if lost.

## Local demo

From the repo root (.NET 11):
```shell
dotnet run .contrib/SeedWorkflows.cs -- --serve
```
Sign in at `[http://127.0.0.1:8085](http://127.0.0.1:8085)` with `admin@reef.local` / `reef-dev-password` (localhost only).

The first run creates `data/demo/Reef.db` and `data/demo/Erp.db`, then runs and verifies 15 workflows. A later run with `--serve` keeps your data. A run without `--serve` resets both databases. The script changes nothing while the demo server is running. Output goes to `data/demo/exports`, captured mail to `data/demo/exports/mail`. No internet is needed.

- **UBL 2.1 despatch advice** fails on purpose, its delivery date is empty.
- **WooCommerce order confirmation** uses Smart Sync for 25 orders. Each new order produces one captured email and one order note. The demo starts the local WooCommerce stub on 127.0.0.1:8086, including when launched through the development profiles.
- **Munt account onboarding** uses Smart Sync for 24 sample users. New users get a confirmation email, confirmed users get their terms as a PDF. Each email saves an event to `account_events` in `Erp.db`. An event that cannot be saved is reported by email.
- **Munt account events** publishes the saved events every minute to `account.confirmation-sent` or `account.documents-sent`, through a local stub of the Kafka REST Proxy. Failed events go again on the next run. An event can arrive twice, so consumers skip an `eventId` they have seen.
- **Payment latency** times five calls to the local checkout stub every 5 minutes and mails an alert when the median is over 250 ms. Set `delayMs` in the URL of the call to 400 to see one.
- **ERP order import** starts on a webhook and reads `data/demo/inbound/orders.csv`. One order line is rejected on purpose. The seed prints the webhook URL once.
- **ERP order to despatch** runs on workdays at 06:00 UTC, writes one UBL file per customer, then updates the orders and stock.
- **ERP purchase approval** emails the small order and leaves the large one waiting in the Inbox.

Omit `-- --serve` to reset the data without starting the server.

To run against the demo DB and keys (`data/demo/.core`) directly:
```shell
dotnet run --project Source/Reef
```
Dev profiles pick the demo automatically; set `REEF_DATABASE_PATH=Reef.db` to use the standard database.

## Accounts

CLI recovery commands (bypass web host; honor `Reef:DatabasePath` / `Reef__DatabasePath`):
```shell
Reef.exe accounts list
Reef.exe accounts password <username|email> <password>
Reef.exe accounts create <username> <password> [admin|user]
Reef.exe accounts promote|demote|enable|disable|mfa-reset|delete <username|email>
```

In Docker: `docker compose exec -u app reef dotnet Reef.dll accounts list` to achieve the same result.