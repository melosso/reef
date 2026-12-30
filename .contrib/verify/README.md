# Verification checklist

These scripts run Reef with test data only and check it in a real browser. `checklist.mjs` fills the results below from the reports.

## Run

You need Docker, Node.js, the .NET SDK and a folder with Playwright and Chromium.

1. Start the test services:
   ```bash
   docker run -d --name reef-chain-pg -e POSTGRES_PASSWORD=chain -p 127.0.0.1:18230:5432 postgres:18-alpine
   docker run -d --name reef-chain-mail -p 127.0.0.1:18231:1025 -p 127.0.0.1:18232:8025 axllent/mailpit
   docker run -d --name reef-chain-sql -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD=Verify-Pass-123 -p 127.0.0.1:18234:1433 mcr.microsoft.com/mssql/server:2022-latest
   docker run -d --name reef-sec-pg -e 'POSTGRES_PASSWORD=p;w=1"{x}' -p 127.0.0.1:18330:5432 postgres:18-alpine
   docker run -d --name reef-sec-sql -e ACCEPT_EULA=Y -e 'MSSQL_SA_PASSWORD=Verify;Pa=ss-123' -p 127.0.0.1:18334:1433 mcr.microsoft.com/mssql/server:2022-latest
   docker run -d --name reef-sec-my -e 'MYSQL_ROOT_PASSWORD=My;Pa=ss-123' -p 127.0.0.1:18336:3306 mysql:8.4
   docker run -d --name reef-sec-mq -e RABBITMQ_DEFAULT_USER=reef -e 'RABBITMQ_DEFAULT_PASS=Mq/p@ss:1%+' -p 127.0.0.1:18337:5672 rabbitmq:4.4-alpine
   docker run -d --name reef-sec-az -p 127.0.0.1:18338:10000 mcr.microsoft.com/azure-storage/azurite azurite-blob --blobHost 0.0.0.0 --skipApiVersionCheck
   docker run -d --name reef-sec-kafka --env-file .contrib/verify/kafka.env -p 127.0.0.1:18339:9092 apache/kafka:4.4.0
   ```
2. Publish the working tree to `$PUB_DIR/pub-HEAD`.
3. Set `PUB_DIR`, `WORK_DIR` (an empty folder for reports) and `PLAYWRIGHT_DIR`.
4. Run the chain: `node .contrib/verify/chain.mjs`
5. Run the browser checks: `node .contrib/verify/server.mjs start`, then `pages.mjs`, `forms.mjs`, `flows.mjs`, `sweep.mjs`, `secrets.mjs` and `export.mjs`. Restart the server before each script, or give each script its own `WORK_DIR` and `UI_PORT` to run them at the same time.
6. Update this page: `node .contrib/verify/checklist.mjs`

| Script | Checks |
| --- | --- |
| `chain.mjs` | Export, check, remap, import, upgrade, rollback, outage and crash over five instances |
| `pages.mjs` | Every route in each size and theme, access per role, server errors, offline and slow network |
| `forms.mjs` | The five record forms: empty, long, special and hostile input, double save, cancel, keyboard |
| `flows.mjs` | Sign-in, shell, runs, inbox, admin, account, editor and Smart Sync state |
| `sweep.mjs` | Every control on every route, and the settings of every step type |
| `secrets.mjs` | Secrets in connection strings against real servers, and a search for their values in responses, pages, MCP, logs and database files |
| `export.mjs` | The export of `seed.sh --export` with locks, timeouts, closed connections, busy files and parallel runs |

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

## Last run

Date: 2026-12-30. Not applicable: 3. Blocked: 0. Flaky: 0. Hops: dev (HEAD), staging (v0.8.0), homelab-a (HEAD), homelab-b (v0.7.0), prod (HEAD).

| Script | Total | Passed | Failed |
| --- | --- | --- | --- |
| chain | 300 | 300 | 0 |
| pages | 2239 | 2239 | 0 |
| forms | 235 | 235 | 0 |
| flows | 264 | 264 | 0 |
| sweep | 681 | 681 | 0 |
| secrets | 189 | 189 | 0 |
| export | 21 | 21 | 0 |

## Controls per route

The sweep used every control once.

- [x] `/workflows`: a Reef, button New workflow, button Search or run a command, a Overview, a Inbox, button Collapse sidebar, a Admin, button Account menu, a #, a Workflows, a Executions, a Connections, a Secrets, a Destinations, a Templates, input Search workflows, select Last run, button Select …, button Name, button Triggers, button Last run, button Updated, button Status, input Select …, a Failing orders, a Failed just now, button Run …, a Good orders, a Success just now, a Hourly orders, a Mail with approval, a Thirty steps, a Very long name with many words to see how rows, headers and , a Webhook orders
- [x] `/connections/new`: button Close panel, input Name, select Type, button Insert example, textarea Connection string, input Tags, button Test connection, button Save
- [x] `/secrets`: button New secret, a #, a Workflows, a Executions, a Connections, a Secrets, a Destinations, a Templates, input Search secrets, button Name, button Type, button Allowed host, button Updated, button Edit …, button Delete …
- [x] `/workflows/new`: button Expand sidebar, a Workflows, input Name, input Workflow is on, button Workflow settings, button Save, button Run …, button Disable, button Duplicate, button Delete, div Handle, button Add or connect a step after success, button Fit, button Zoom in, button Zoom out, button #%, button Tidy up, button Add step, button Add note, button Setup, button Logs
- [x] `/connections`: button New connection, a #, a Workflows, a Executions, a Connections, a Secrets, a Destinations, a Templates, input Search connections, select Tag, button Name, button Type, button Tags, button Last test, button Status, button erp, button test, button Edit …, button Delete …, button &lt;b>x&lt;/b>
- [x] `/connections/:id`: button Close panel, input Name, select Type, textarea Connection string, input Tags, button Delete, button Turn off, button Test connection, button Save
- [x] `/workflows/:id failing`: a Workflows, span Failing orders, input Workflow is on, button Workflow settings, button Insert a step here, button Delete …, button Run …, button Disable, button Duplicate, button Delete, div Handle, button Add or connect a step after success, button Editor, button Executions, button Fit, button Zoom in, button Zoom out, button #%, button Tidy up, button Add step, button Add note, button Setup, button Logs
- [x] `/workflows/:id webhook`: a Workflows, span Webhook orders, input Workflow is on, button Workflow settings, button Insert a step here, button Delete …, button Open webhook, button Disable, button Duplicate, button Delete, div Handle, button Add or connect a step after success, button Run …, button Add or connect a step after true, button Add or connect a step after false, button Editor, button Executions, button Fit, button Zoom in, button Zoom out, button #%, button Tidy up, button Add step, button Add note, button Setup, button Logs
- [x] `/workflows/:id`: a Workflows, span Good orders, input Workflow is on, button Workflow settings, button Insert a step here, button Delete …, button Run …, button Disable, button Duplicate, button Delete, div Handle, button Add or connect a step after success, button Add or connect a step after true, button Add or connect a step after false, button Editor, button Executions, button Fit, button Zoom in, button Zoom out, button #%, button Tidy up, button Add step, button Add note, button Setup, button Logs
- [x] `/workflows/:id 30 steps`: a Workflows, span Thirty steps, input Workflow is on, button Workflow settings, button Insert a step here, button Delete …, button Run …, button Disable, button Duplicate, button Delete, div Handle, button Add or connect a step after success, button Editor, button Executions, button Fit, button Zoom in, button Zoom out, button #%, button Tidy up, button Add step, button Add note, button Setup, button Logs
- [x] `/secrets/new`: button Close panel, input Name, select Type, input Value, input Allowed host, button Save
- [x] `/secrets/:id`: button Close panel, input Name, select Type, input Value, input Allowed host, button Delete, button Save
- [x] `/destinations`: button New destination, a #, a Workflows, a Executions, a Connections, a Secrets, a Destinations, a Templates, input Search destinations, select Type, button Name, button Type, button Description, button Tags, button Status, button Edit …, button Delete …
- [x] `/destinations/new`: button Close panel, input Name, select Type, input Description, input Tags, input Base path, input Resolve the path relative to the Reef folder, button Test connection, button Save
- [x] `/destinations/:id`: button Close panel, input Name, select Type, input Description, input Tags, select Provider, input SMTP host, input SMTP port, select Authentication, input Username, input Password or app password, input From address, input From name, button Delete, button Turn off, button Test connection, button Save
- [x] `/templates`: button Template gallery, button New template, a #, a Workflows, a Executions, a Connections, a Secrets, a Destinations, a Templates, input Search templates, select Type, button Name, button Type, button Format, button Tags, button Status, button Edit …, button Export CSV - Pipe Delimited as TOML, button Delete …, button Export CSV - Tab Delimited as TOML, button Export FOR JSON AUTO as TOML, button Export FOR JSON PATH as TOML, button Export FOR XML AUTO as TOML, button Export FOR XML PATH as TOML, button Export Fixed-Width Text as TOML, button Export HTML - Data Table as TOML, button Export JSON - Nested Catalog Structure as TOML, button Export JSON - Simple Array as TOML, button Export Order mail as TOML, button Export XML - Items with Attributes as TOML, button Export XML - SOAP Envelope as TOML
- [x] `/templates/new`: button Close panel, input Name, select Type, input Description, div Template, button Validate, button Preview, select Output format, input Tags, input Active template, button Save
- [x] `/templates/:id`: button Close panel, input Name, select Type, input Description, div Template, button Validate, button Preview, select Output format, input Tags, input Active template, button Delete, button Save
- [x] `/jobs`: a Go back, a System, a Logs, a Audit log, a Users, a API keys, a OIDC, a MCP, a Context, a Notifications, a Email templates, a Jobs, a Danger zone, button New job, input Search jobs, select Health, select Status, button Job, button Schedule, button Status, button Health, button Runs, button Run …, button History of …, button Edit …, button Delete …
- [x] `/executions`: button Refresh, a #, a Workflows, a Executions, a Connections, a Secrets, a Destinations, a Templates, input Search runs, select Workflow, select Status, select Started, button Workflow, button Trigger, button Status, button Reason, button Started, button Duration, a Failing orders, a Thirty steps, a Good orders, a Mail with approval, select Rows per page, button Next page
- [x] `/executions/:id`: button Close panel, a System logs, button Open in editor, button Run …
- [x] `/inbox`: button Resize inbox list, button Pending #, button Approved #, button History #, input Select …, button Order # # minute ago Mail with approval
- [x] `/inbox/history`: button Resize inbox list, button Pending #, button Approved #, button History #
- [x] `/admin`: a System, a Logs, a Audit log, a Users, a API keys, a OIDC, a MCP, a Context, a Notifications, a Email templates, a Jobs, a Danger zone, a # of #, a #
- [x] `/admin/logs`: select Log history, select Filter by workflow, input Search logs, input Auto-refresh (#s), button Refresh, button All #, button Fatal #, button Error #, button Warning #, button Information #, button Debug #, button Copy …, select Rows per page
- [x] `/admin/audit`: select Entity type, select Action, input Username, button Refresh, button Time, button Action, button Entity, button Performed by, button Changes, button Show changes, select Rows per page, button Next page
- [x] `/admin/users`: button New user, button Username, button Role, button Status, button Last seen, button Created, button Edit …, button Delete …
- [x] `/admin/api-keys`: button New API key, button Name, button Status, button Created, button Expires, button Last used
- [x] `/admin/oidc`: input OIDC sign-in enabled, input Provider name, input Issuer URL, button Copy …, input Client ID, input Client secret, input Scopes, input Username claim, input Email claim, input Create accounts on first sign-in, button Save settings
- [x] `/admin/mcp`: input MCP access enabled, button Save settings, button Copy …, input Build workflows, input Build with Code, input Add preferences, input Expose new workflows, input Failing orders, input Good orders, input Hourly orders, input Mail with approval, input Thirty steps, input Very long name with many words to see how rows, headers and , input Webhook orders, button New client
- [x] `/admin/context`: button New preference, button New skill, button View …
- [x] `/admin/notifications`: input Send email notifications, button Send test email, button Save settings, select Email destination, input Recipients, input Add a link button to Reef, input Database size above threshold, input Threshold in MB, input New pending email approvals, input Workflow failed, input Workflow succeeded, input Job failed, input Job succeeded, input API key created, input User created, input Webhook created
- [x] `/admin/danger`: input Keep entries from the last days, button Delete …, input Keep executions from the last days, button Reset database
- [x] `/admin/email-templates`: select Notification, button Preview, button Reset to default, button Save template, input Subject, input Button text, input Button URL, div HTML body
- [x] `/account`: input Display name, input Email, button Change password, button Set up, select Theme
- [x] `/account/security`: input Display name, input Email, button Change password, button Set up, select Theme
- [x] `/nope (not found)`: a Open overview

## Step types

- [x] manual
- [x] schedule
- [x] webhook
- [x] queue
- [x] query
- [x] fetch
- [x] parse
- [x] mapping
- [x] set
- [x] code
- [x] sort
- [x] deltasync
- [x] split
- [x] splitout
- [x] template
- [x] if
- [x] switch
- [x] loop
- [x] wait
- [x] approval
- [x] merge
- [x] destination
- [x] email
- [x] write
- [x] publish
- [x] command
