#!/usr/bin/env node
// Starts one Reef with test data for ui.mjs. Usage: server.mjs start | stop
import { spawn, execFile } from 'node:child_process';
import { mkdirSync, rmSync, writeFileSync, readFileSync, openSync, existsSync } from 'node:fs';
import { join } from 'node:path';
import { promisify } from 'node:util';
import { solve } from './signin.mjs';

const { PUB_DIR: PUB, WORK_DIR: WORK } = process.env;
if (!PUB || !WORK) throw new Error('Set PUB_DIR and WORK_DIR');
const run = promisify(execFile);
const dir = join(WORK, 'ui');
const state = join(WORK, 'ui-server.json');
const port = process.env.UI_PORT ?? '18250';
const base = `http://127.0.0.1:${port}`;
const password = 'Verify-Pass-123';

if (existsSync(state)) {
  const { pid } = JSON.parse(readFileSync(state));
  try {
    process.kill(pid);
  } catch {}
  await new Promise((r) => setTimeout(r, 1500));
  rmSync(state);
}
if (process.argv[2] === 'stop') process.exit();

rmSync(dir, { recursive: true, force: true });
mkdirSync(join(dir, 'data'), { recursive: true });
await run('cp', ['-alfT', join(PUB, 'pub-HEAD'), join(dir, 'app')]);
const env = {
  ...process.env,
  ENCRYPTION_KEY: 'verify-key-0123456789abcdef-0123456789',
  JWT_SECRET_KEY: 'jwt-verify-0123456789abcdef0123456789abcdef',
  DATABASE_PATH: join(dir, 'data', 'Reef.db'),
  EXPORTS_PATH: join(dir, 'exports'),
  LISTEN_PORT: port,
  LOCALHOST_ONLY: 'true',
  DOTNET_ENVIRONMENT: 'Production',
};
const log = openSync(join(dir, 'console.log'), 'a');
const child = spawn('dotnet', ['Reef.dll'], { cwd: join(dir, 'app'), env, stdio: ['ignore', log, log], detached: true });
child.unref();
for (let i = 0; !(await fetch(`${base}/health`).catch(() => null))?.ok; i++) {
  if (i > 300) throw new Error('Reef did not start');
  await new Promise((r) => setTimeout(r, 100));
}
await run('dotnet', ['Reef.dll', 'accounts', 'create', 'admin@reef.local', password, 'admin'], { cwd: join(dir, 'app'), env });

const signIn = await fetch(`${base}/api/auth/login`, { method: 'POST', headers: { 'Content-Type': 'application/json', Origin: base }, body: JSON.stringify({ username: 'admin@reef.local', password, altcha: await solve(base) }) });
const { token } = await signIn.json();
async function call(method, path, body) {
  const res = await fetch(base + path, { method, headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json', Origin: base }, body: body && JSON.stringify(body) });
  const text = await res.text();
  if (!res.ok) throw new Error(`${method} ${path}: ${res.status} ${text}`);
  return text && JSON.parse(text);
}

await call('POST', '/api/admin/users', { username: 'user@reef.local', password, role: 'User' });
const long = 'Very long name with many words to see how rows, headers and cards wrap '.repeat(2).trim().slice(0, 100);
const shop = await call('POST', '/api/connections', { name: 'Shop', type: 'Sqlite', connectionString: `Data Source=${join(dir, 'data', 'shop.db')}`, tags: 'erp, test', isActive: true, hash: '' });
await call('POST', '/api/connections', { name: long, type: 'Sqlite', connectionString: `Data Source=${join(dir, 'data', 'other.db')}`, tags: '<b>x</b>', isActive: false, hash: '' });
const mail = await call('POST', '/api/destinations', { name: 'Mail', type: 'Email', isActive: true, configurationJson: JSON.stringify({ EmailProvider: 'SMTP', SmtpServer: '127.0.0.1', SmtpPort: 18231, SecurityMode: 'None', FromAddress: 'ui@example.com', TimeoutSeconds: 5 }) });
const template = await call('POST', '/api/templates', { name: 'Order mail', type: 'ScribanTemplate', outputFormat: 'HTML', template: '<p>{{ rows[0].id }}</p>' });
const secret = await call('POST', '/api/secrets', { name: 'SHOP_KEY', value: 'verify-secret', host: 'api.example.com' });

const node = (id, type, x, config = {}, y = 0) => ({ id, type, x: x * 280, y, config });
const edge = (from, to, fromPort = 'main') => ({ from, fromPort, to, toPort: 'main' });
const rows = "SELECT 1 AS id, 'a@example.com' AS email, 150 AS total UNION ALL SELECT 2, 'b@example.com', 5";
const read = (query) => ({ ConnectionId: shop.id, Query: query });
const workflow = (name, nodes, edges, more = {}) => call('POST', '/api/workflows', { name, active: true, nodes, edges, ...more });
const ids = {
  good: await workflow('Good orders', [node('start', 'manual', 0), node('rows', 'query', 1, read(rows)), node('big', 'if', 2, { Column: 'total', Operator: 'greaterThan', Value: '100' })], [edge('start', 'rows'), edge('rows', 'big')]),
  failing: await workflow('Failing orders', [node('start', 'manual', 0), node('rows', 'query', 1, read('SELECT * FROM missing_table'))], [edge('start', 'rows')]),
  approval: await workflow('Mail with approval', [node('start', 'manual', 0), node('rows', 'query', 1, read(rows)), node('mail', 'email', 2, { DestinationId: mail.id, TemplateId: template.id, RecipientsFrom: 'Column', RecipientsColumn: 'email', Subject: 'Order {{ json.id }}', RequireApproval: true })], [edge('start', 'rows'), edge('rows', 'mail')]),
  hook: await workflow('Webhook orders', [node('hook', 'webhook', 0, { KeepRequest: true }), node('big', 'if', 1, { Column: 'total', Operator: 'greaterThan', Value: '100' })], [edge('hook', 'big')]),
  schedule: await workflow('Hourly orders', [node('tick', 'schedule', 0, { Repeat: 'Interval', EveryMinutes: 600 }), node('rows', 'query', 1, read(rows))], [edge('tick', 'rows')]),
  large: await workflow('Thirty steps', Array.from({ length: 30 }, (_, i) => (i ? node(`s${i}`, 'query', i % 6, read(rows), Math.floor(i / 6) * 160) : node('s0', 'manual', 0))), Array.from({ length: 29 }, (_, i) => edge(`s${i}`, `s${i + 1}`))),
  long: await workflow(long, [node('start', 'manual', 0)], [], { active: false }),
};
for (let i = 0; i < 30; i++) await call('POST', `/api/workflows/${i % 5 ? ids.good.id : ids.failing.id}/run`);
await call('POST', `/api/workflows/${ids.approval.id}/run`);
const [execution] = await call('GET', `/api/workflows/${ids.failing.id}/executions`);
writeFileSync(state, JSON.stringify({ pid: child.pid, base, password, token, ids: { ...Object.fromEntries(Object.entries(ids).map(([k, v]) => [k, v.id])), connection: shop.id, destination: mail.id, template: template.id, secret: secret.id, execution: execution.id } }, null, 2));
console.log(readFileSync(state, 'utf8').replace(token, '...'));
process.exit();
