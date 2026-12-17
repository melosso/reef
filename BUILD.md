## Build

Run them in two terminals:

Terminal 1, backend on http://localhost:8085:
```shell
cd Source/Reef
dotnet run
```

Use dotnet run -p:SkipWebBuild=true to skip building the web UI. You don't need that build in development, since the Vite server serves the UI.

Terminal 2, web UI on http://localhost:3000, reloading as you edit:
```shell
cd Source/Reef.Web
npm install    # first time only
npm run dev
```

Open http://localhost:3000. Vite forwards /api and /health to 8085. If the backend runs on another port, start Vite with REEF_BACKEND=http://localhost:<port> npm run dev.

A fresh database gets an admin account `admin-<random>@reef.local` with a one-time password. Both are logged once at startup. Reef asks for a new password at the first sign-in. Lost them? Use `accounts list` and `accounts password` below.
## Accounts

Manage accounts from the shell when nobody can sign in. The command runs instead of the web host and reads `Reef:DatabasePath` or `Reef__DatabasePath`.
```shell
Reef.exe accounts list
Reef.exe accounts password <username|email> <password>
Reef.exe accounts create <username> <password> [admin|user]
Reef.exe accounts promote|demote|enable|disable|mfa-reset|delete <username|email>
```

In Docker: `docker compose exec -u app reef dotnet Reef.dll accounts list`.
