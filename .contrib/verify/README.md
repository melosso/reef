# Verification checklist

These scripts run Reef with test data only and check it in a real browser. `checklist.mjs` fills the results below from the reports.

## Run

You need Docker, Node.js, the .NET SDK and a folder with Playwright and Chromium.

1. Start the test services:
   ```bash
   docker run -d --name reef-chain-pg -e POSTGRES_PASSWORD=chain -p 127.0.0.1:18230:5432 postgres:18-alpine
   docker run -d --name reef-chain-mail -p 127.0.0.1:18231:1025 -p 127.0.0.1:18232:8025 axllent/mailpit
   ```
2. Publish the working tree to `$PUB_DIR/pub-HEAD`.
3. Set `PUB_DIR`, `WORK_DIR` (an empty folder for reports) and `PLAYWRIGHT_DIR`.
4. Run the chain: `node .contrib/verify/chain.mjs`
5. Run the browser checks: `node .contrib/verify/server.mjs start`, then `pages.mjs`, `forms.mjs`, `flows.mjs` and `sweep.mjs`. Restart the server before each script.
6. Update this page: `node .contrib/verify/checklist.mjs`

| Script | Checks |
| --- | --- |
| `chain.mjs` | Export, check, remap, import, upgrade, rollback, outage and crash over five instances |
| `pages.mjs` | Every route in each size and theme, access per role, server errors, offline and slow network |
| `forms.mjs` | The five record forms: empty, long, special and hostile input, double save, cancel, keyboard |
| `flows.mjs` | Sign-in, shell, runs, inbox, admin, account, editor and Smart Sync state |
| `sweep.mjs` | Every control on every route, and the settings of every step type |

## Edge cases

| Group | Where |
| --- | --- |
| Input: empty, invalid, longest, special characters, injection | `forms`, `flows` |
| Data: none, one, many, long text, missing, duplicate | `pages`, `forms`, backend tests |
| Network: loading, slow, 500, offline and back | `pages` |
| Interaction: double click, repeated submit, cancel, keyboard, focus | `forms`, `flows` |
| Navigation: reload, back, deep link, unknown route, query | `pages`, `flows` |
| Access: signed out, expired session, each role, direct calls | `pages`, `flows`, backend tests |
| Display: tablet, desktop, light, dark, 200% text | `pages`, `flows` |

## Not applicable

- Phones below 768 px: Reef supports desktop and tablet only.
- Languages and right-to-left layout: Reef has one language. The forms do test right-to-left input.
- Hash in the address: Reef does not use it.

<!-- results -->
