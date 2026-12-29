#!/usr/bin/env node
// Stresses the order export of seed.sh: SQL Server to a file, Smart Sync over the file, a stored procedure back
import { execFile, spawn } from 'node:child_process';
import { chmodSync, existsSync, readFileSync, readdirSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { promisify } from 'node:util';

const WORK = process.env.WORK_DIR;
const { base, token, password } = JSON.parse(readFileSync(join(WORK, 'ui-server.json')));
const [CONTAINER, PASSWORD, ROWS] = ['reef-chain-sql', 'Verify-Pass-123', 5000];
const FOLDER = join(WORK, 'ui', 'app', 'exports', 'demo', 'export');
const NAME = 'Demo order export (stored procedure)';
const run = promisify(execFile);
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const started = Date.now();
const results = [];
const ok = (name, pass, found = '') => {
  results.push({ name, pass: !!pass, found: pass ? undefined : String(found).slice(0, 500) });
  if (!pass) console.log(`FAIL ${name}: ${String(found).slice(0, 500)}`);
};

const docker = ['exec', '-e', `SQLCMDPASSWORD=${PASSWORD}`, CONTAINER, '/opt/mssql-tools18/bin/sqlcmd', '-C', '-S', 'localhost', '-U', 'sa', '-d', 'ReefDemo', '-I', '-b', '-h', '-1', '-W', '-Q'];
const sql = async (query) => (await run('docker', [...docker, `SET NOCOUNT ON; ${query}`])).stdout.trim();
async function api(method, path, body) {
  const res = await fetch(base + path, { method, headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' }, body: body && JSON.stringify(body) });
  const text = await res.text();
  if (!res.ok) throw new Error(`${method} ${path}: ${res.status} ${text}`);
  return text && JSON.parse(text);
}

await run(join(import.meta.dirname, '../../Source/Reef/seed.sh'), ['--reset', '--export'], {
  env: { ...process.env, REEF_URL: base, REEF_PASSWORD: password, REEF_APP_DIR: join(WORK, 'ui', 'app'), REEF_SQL_CONTAINER: CONTAINER, REEF_SQL_PORT: '18234', REEF_SQL_PASSWORD: PASSWORD, REEF_SQL_ROWS: String(ROWS) },
}).catch((e) => ok('Seed script succeeds', false, e.stdout + e.stderr));
const list = await api('GET', '/api/workflows?pageSize=200');
const { id } = (list.data ?? list).find((w) => w.name === NAME);

const start = async () => {
  const { id: runId } = await api('POST', `/api/workflows/${id}/run`);
  const done = await api('GET', `/api/workflow-executions/${runId}`);
  const step = (name) => done.nodes.filter((n) => n.nodeId === name);
  return { ok: done.status === 'Success', error: done.errorMessage ?? '', sent: step('changes')[0]?.rowCount, calls: step('mark').filter((n) => n.status !== 'Skipped').length };
};
const settings = async (change) => {
  const doc = await api('GET', `/api/workflows/${id}`);
  change(Object.fromEntries(doc.nodes.map((n) => [n.id, n.config])));
  await api('PUT', `/api/workflows/${id}`, doc);
};
// Every exported value equals its source, so no row is lost, cut or mixed up
const WRONG = "SELECT COUNT(*) FROM orders WHERE exported_at IS NULL OR customer <> exported_customer OR ISNULL(note, '') <> ISNULL(exported_note, '') OR total <> exported_total";
const wrong = async () => Number(await sql(WRONG));
const change = (count) => sql(`UPDATE orders SET total += 1, note = CONCAT('Changed ', NEWID(), CHAR(10), '"x", y') WHERE id IN (SELECT TOP (${count}) id FROM orders ORDER BY NEWID())`);
const lock = (seconds) => sql(`BEGIN TRAN; UPDATE orders WITH (TABLOCKX) SET total = total; WAITFOR DELAY '00:00:${String(seconds).padStart(2, '0')}'; ROLLBACK`);
const kill = () => sql("DECLARE @s nvarchar(max) = ''; SELECT @s += CONCAT('KILL ', session_id, ';') FROM sys.dm_exec_sessions WHERE program_name = 'Reef'; EXEC(@s)").catch(() => {});
const openTransactions = async () => Number(await sql("SELECT COUNT(*) FROM sys.dm_exec_sessions WHERE program_name = 'Reef' AND open_transaction_count > 0"));
const leftovers = () => readdirSync(FOLDER).filter((f) => f !== 'orders.csv');

ok('Seeded run writes every order back', (await wrong()) === 0, await wrong());
let r = await start();
ok('Run without changes calls no procedure', r.ok && r.sent === 0 && r.calls === 0, JSON.stringify(r));
await change(120);
r = await start();
ok('Only changed orders are sent', r.ok && r.sent === 120 && (await wrong()) === 0, JSON.stringify(r));

await change(50);
let held = lock(4);
await sleep(700);
r = await start();
await held;
ok('Run waits for a short table lock', r.ok && r.sent === 50 && (await wrong()) === 0, JSON.stringify(r));

// The lock starts after the query, so the procedure meets it
await settings((c) => (c.mark.TimeoutSeconds = 1));
await sql("EXEC('CREATE OR ALTER TRIGGER slow ON orders AFTER UPDATE AS IF APP_NAME() = ''Reef'' WAITFOR DELAY ''00:00:03'' ')");
await change(30);
r = await start();
ok('Procedure timeout fails the run in plain words', !r.ok && /did not finish within 1 second\./.test(r.error), r.error);
ok('Procedure timeout leaves no open transaction', (await openTransactions()) === 0);
ok('Procedure timeout changes no order', (await wrong()) === 30, await wrong());
await settings((c) => (c.mark.TimeoutSeconds = 30));
const broken = start();
await sleep(2000);
await kill();
r = await broken;
ok('Connection closed during the procedure fails the run', !r.ok && r.error.length > 10, JSON.stringify(r));
ok('Closed procedure changes no order', (await wrong()) === 30, await wrong());
await sql('DROP TRIGGER slow');
r = await start();
ok('Next run sends the same orders again', r.ok && r.sent === 30 && (await wrong()) === 0, JSON.stringify(r));

await change(40);
held = lock(3);
await sleep(700);
const waiting = start();
await sleep(800);
await kill();
r = await waiting;
await held;
ok('Query tries again after its connection is closed', r.ok && r.sent === 40 && (await wrong()) === 0, JSON.stringify(r));

await change(20);
chmodSync(FOLDER, 0o555);
setTimeout(() => chmodSync(FOLDER, 0o755), 2500);
r = await start();
ok('Run waits for a busy folder', r.ok && r.sent === 20 && (await wrong()) === 0, JSON.stringify(r));
await change(20);
chmodSync(FOLDER, 0o555);
r = await start();
chmodSync(FOLDER, 0o755);
ok('Folder without access fails the run', !r.ok && /upload failed/.test(r.error), r.error);
r = await start();
ok('Next run exports after the folder is back', r.ok && r.sent === 20 && (await wrong()) === 0, JSON.stringify(r));
const holder = spawn('python3', ['-c', 'import fcntl,sys,time; f=open(sys.argv[1],"r+"); fcntl.flock(f,fcntl.LOCK_EX); print("held",flush=True); time.sleep(30)', join(FOLDER, 'orders.csv')]);
await new Promise((done) => holder.stdout.once('data', done));
await change(10);
r = await start();
holder.kill();
ok('Run replaces a file that a reader holds', r.ok && r.sent === 10 && (await wrong()) === 0, JSON.stringify(r));

await change(200);
const parallel = await Promise.all([1, 2, 3, 4, 5].map(start));
ok('Five runs at the same time end well', parallel.every((p) => p.ok) && (await wrong()) === 0, JSON.stringify(parallel));

// Random trouble while runs go on, then one quiet run must repair everything
const until = Date.now() + 20_000;
const outcomes = [];
const trouble = async () => {
  while (Date.now() < until) {
    const pick = Math.floor(Math.random() * 4);
    if (pick === 0) await lock(1 + Math.floor(Math.random() * 2)).catch(() => {});
    else if (pick === 1) await kill();
    else if (pick === 2) {
      chmodSync(FOLDER, 0o555);
      await sleep(Math.random() * 1500);
      chmodSync(FOLDER, 0o755);
    } else await change(25).catch(() => {});
    await sleep(Math.random() * 400);
  }
};
const runs = async () => {
  while (Date.now() < until) outcomes.push(await start());
};
await Promise.all([trouble(), runs(), runs()]);
chmodSync(FOLDER, 0o755);
r = await start();
ok('Quiet run after the trouble succeeds', r.ok, JSON.stringify(r));
ok('No order is lost after the trouble', (await wrong()) === 0, await wrong());
ok('Failed runs say what went wrong', outcomes.filter((o) => !o.ok).every((o) => o.error.length > 10 && !/Exception:|Exception while/.test(o.error)), JSON.stringify([...new Set(outcomes.map((o) => o.error))]));
ok('No unfinished files are left', leftovers().length === 0, leftovers());
ok('No transaction is left open', (await openTransactions()) === 0);
console.log(`trouble: ${outcomes.length} runs, ${outcomes.filter((o) => !o.ok).length} failed`);
for (const e of new Set(outcomes.filter((o) => !o.ok).map((o) => o.error.slice(0, 160)))) console.log(`  ${e}`);

const failed = results.filter((x) => !x.pass);
writeFileSync(join(WORK, 'export-report.json'), JSON.stringify({ total: results.length, failed: failed.length, results }, null, 1));
console.log(`${results.length - failed.length} of ${results.length} passed in ${((Date.now() - started) / 1000).toFixed(0)} s`);
process.exit(failed.length ? 1 : 0);
