> [!CAUTION]
> Back up before upgrading. The first start converts every export and import profile into a workflow and removes the profile tables.

Reef 1.0.0 replaces profiles with workflows: a canvas of connected steps with triggers, branches, loops and expressions. Every page, the dashboard and the run history work on workflows.

### Before you upgrade

Check each item. Skip the items that do not apply to your instance.

1. **Backup.** Back up `Reef.db` and the `.core` folder. Reef also writes `Reef.pre-workflows-<timestamp>.db` next to the database before the conversion.
2. **Conversion.** The first start converts export and import profiles, their schedules and their webhooks into workflows. The startup log names each converted workflow and lists conversion notes as warnings. A profile that fails to convert is logged as an error and stays in the backup.
3. **Schema.** The first start rebuilds `Workflows`, `WorkflowExecutions`, `NodeRuns` and `DeltaSyncState`. The database uses SQLite WAL mode.
4. **API clients.** `/api/profiles`, `/api/import-profiles`, `/api/profile-documents` and `/api/executions` are removed. Use `/api/workflows`, `/api/workflows/{id}/run` and `/api/workflow-executions`. Workflow webhook triggers use `/webhooks/workflows/{token}`.
5. **Docker.** Reef runs as the non-root user `app` (uid 1654). On start the container hands the data, `.core`, log and exports folders to that user, including a bind mounted `./exports`. Run CLI commands with `docker compose exec -u app reef dotnet Reef.dll accounts list`.
6. **Scripts and local paths.** Command steps, local write paths and network share fetch steps require the `Admin` role.

### New

- Workflow canvas: drag, drop and connect steps, select several steps, undo deletes from a toast, tidy up by rank, minimap on large graphs.
- Step types: manual, schedule and webhook triggers, query, fetch, parse, mapping, smart sync, split, template, if, switch, merge, loop, destination, email, write and command.
- Execution order, loops with a pass limit and expressions follow n8n. Steps without input are skipped and pass the empty input on. Any step can continue on error.
- Smart sync state is saved only for branches that succeed. Destination files are removed when a run fails.
- Step inspector with input, settings and output side by side, and the last run inside the output. Test one step with posted rows.
- A failed run opens on the canvas at the failed step, from the runs list or from its toast. Run errors name the step by its label.
- Workflow emails can be held for approval by role, with a success threshold.
- Workflows list filters by last run and sorts by name or last run. Runs are listed across workflows.
- Dashboard shows upcoming workflows, recent runs and failing rows.
- Publish a workflow with a switch. Collapsible sidebar on every page. Arrow keys move between tabs.
- Accounts CLI: `rename` command.
- `Source/Reef/seed.sh` adds nine demo workflows: schedule, Smart Sync, template, import, switch and if routing, split per country, merge join, batch loop and a webhook intake.

### Fixes

- Security: HTTP fetch steps and HTTP destinations refuse link-local addresses such as the cloud metadata endpoint `169.254.169.254`. Reef checks the resolved address before it connects.
- Security: Sign-in with an unknown email takes as long as a wrong password.
- Security: Workflow step secrets are encrypted and masked in responses. A stored secret must be entered again when its target changes.
- SendGrid and Resend sends retry on 408, 429, 5xx and timeouts, and honor `Retry-After`.
- A new OAuth token is fetched after the SMTP server rejects one.
- Runs interrupted by a restart are marked failed.
- Parallel saves wait for the SQLite write lock.
- Blank names and malformed request bodies return `400`.
- Health and startup records report the release version.
- The exports folder is read from `EXPORTS_PATH` (`Reef:ExportsPath`) everywhere.
