#!/usr/bin/env node
// Uses secrets in connection strings against real servers, and searches every response, page, log and database file for their values
import { createServer } from 'node:http';
import { readFileSync, readdirSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { check, chromium, pool, results, server, settle, signIn, watch } from './browser.mjs';
import { inspect } from './inspect.mjs';

const started = Date.now();
const WORK = process.env.WORK_DIR;
const AZURE_KEY = 'Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw==';
const ECHO = 'Echo/S3cret"9+z';
// Values hold the characters that end a value in a connection string or a URL
const SERVICES = {
  PostgreSQL: { value: 'p;w=1"{x}', text: 'Host=127.0.0.1;Port=18330;Username=postgres;Password=***' },
  SqlServer: { value: 'Verify;Pa=ss-123', text: 'Server=127.0.0.1,18334;User Id=sa;Password=***;TrustServerCertificate=True' },
  MySQL: { value: 'My;Pa=ss-123', text: 'Server=127.0.0.1;Port=18336;User=root;Password=***;Database=mysql' },
  RabbitMQ: { value: 'Mq/p@ss:1%+', text: 'amqp://reef:***@127.0.0.1:18337/' },
  Kafka: { value: 'Kf;Pa=ss-1', text: 'Servers=127.0.0.1:18339;Username=reef;Password=***;Mechanism=PLAIN' },
};
const values = [...Object.values(SERVICES).map((s) => s.value), AZURE_KEY, ECHO];
const forms = values.flatMap((v) => [v, JSON.stringify(v).slice(1, -1), encodeURIComponent(v), Buffer.from(v).toString('base64')]);
const leaks = (text) => forms.filter((f) => text.includes(f)).length;

const browser = await chromium.launch();
const [admin, user] = await Promise.all([signIn(browser, 'admin@reef.local'), signIn(browser, 'user@reef.local')]);
let bodies = 0;
const open = async (state, size = [1440, 900], theme = 'light') => {
  const page = await (await browser.newContext({ baseURL: server.base, storageState: state, viewport: { width: size[0], height: size[1] }, colorScheme: theme, reducedMotion: 'reduce' })).newPage();
  page.on('response', async (r) => {
    if (!r.url().includes('/api/')) return;
    const text = await r.text().catch(() => '');
    bodies++;
    if (leaks(text)) check('responses', 'No secret in a response', false, `${r.request().method()} ${r.url()}`);
  });
  return page;
};
const headers = { Authorization: `Bearer ${server.token}`, 'Content-Type': 'application/json', Origin: server.base };
const api = async (method, path, body) => {
  const res = await fetch(server.base + path, { method, headers, body: body && JSON.stringify(body) });
  const text = await res.text();
  check('api', `${method} ${path.replace(/[0-9A-Z]{26}/g, ':id')} has no secret`, !leaks(text), path);
  return { status: res.status, body: text ? JSON.parse(text) : null };
};
const toast = async (page, pattern) => page.locator('[data-sonner-toast]', { hasText: pattern }).first().waitFor({ timeout: 15000 }).then(() => true, () => false);
const toasts = (page) => page.locator('[data-sonner-toast]').allInnerTexts().then((t) => t.join('|'));
const save = async (page) => {
  await page.locator('.sheet .btn.primary[type=submit]').click();
  await page.waitForSelector('.sheet', { state: 'detached', timeout: 15000 });
};
const addSecret = async (page, name, value, host, type = 'ConnectionPassword') => {
  await page.goto('/secrets/new');
  await page.fill('#s-name', name);
  await page.selectOption('#s-type', type);
  await page.fill('#s-value', value);
  await page.fill('#s-host', host);
  await save(page);
  await page.locator('tbody tr', { hasText: name }).waitFor();
};
const openRow = async (page, path, name) => {
  await page.goto(path);
  await page.locator('tbody tr', { hasText: name }).locator('td').nth(1).click();
  await page.waitForSelector('.sheet');
};

const echo = createServer((q, r) => r.end(JSON.stringify([{ id: 1, sent: q.headers.authorization, url: q.url }])));
await new Promise((r) => echo.listen(0, '127.0.0.1', r));
const echoHost = `http://127.0.0.1:${echo.address().port}`;
const connections = {};
const jobs = [];
const job = (area, body, allow) => jobs.push(async () => {
  const page = await open(admin);
  const issues = watch(page, allow);
  const ok = (name, pass, detail) => check(area, name, pass, detail);
  try {
    await body(page, ok);
  } catch (e) {
    ok('Completes', false, `${e.message} ${await toasts(page).catch(() => '')}`);
  }
  ok('No unexpected errors', !issues.length, issues.join('\n'));
  ok('No secret on the page', !leaks(await page.content()));
  await page.context().close();
});

for (const [type, { value, text }] of Object.entries(SERVICES))
  job(`${type} connection`, async (p, ok) => {
    const secret = `Key ${type}`;
    await addSecret(p, secret, value, '127.0.0.1');
    await p.reload();
    ok('Secret is listed after a reload', await p.locator('tbody tr', { hasText: secret }).filter({ hasText: 'Connection password' }).waitFor({ timeout: 5000 }).then(() => true, () => false));

    await p.goto('/connections/new');
    await p.fill('#c-name', `Db ${type}`);
    await p.selectOption('#c-type', type);
    await p.fill('#c-string', text);
    await p.getByLabel('Insert secret').selectOption(secret);
    ok('Select writes the reference', (await p.inputValue('#c-string')) === text.replace('***', `{{secret:${secret}}}`), await p.inputValue('#c-string'));
    ok('Select is ready again', (await p.getByLabel('Insert secret').inputValue()) === '');
    await p.getByRole('button', { name: 'Test connection' }).click();
    ok('Unsaved connection signs in', await toast(p, /reachable in/), await toasts(p));
    await save(p);
    const row = p.locator('tbody tr', { hasText: `Db ${type}` });
    ok('Test after saving is stored', await row.filter({ hasText: 'Passed' }).waitFor({ timeout: 15000 }).then(() => true, () => false), await row.innerText());

    await openRow(p, '/connections', `Db ${type}`);
    connections[type] = p.url().split('/').pop();
    ok('Saved text is not returned', (await p.inputValue('#c-string')) === '');
    await p.getByRole('button', { name: 'Test connection' }).click();
    ok('Saved connection signs in', await toast(p, /reachable in/), await toasts(p));

    await openRow(p, '/secrets', secret);
    ok('Saved value is not returned', (await p.inputValue('#s-value')) === '');
    await p.fill('#s-name', `Renamed ${type}`);
    await save(p);
    await openRow(p, '/connections', `Db ${type}`);
    await p.getByRole('button', { name: 'Test connection' }).click();
    ok('Connection works after a rename', await toast(p, /reachable in/), await toasts(p));

    await openRow(p, '/secrets', `Renamed ${type}`);
    await p.fill('#s-host', 'db.example.com');
    await p.locator('.sheet .btn.primary[type=submit]').click();
    ok('A new host needs the value again', (await toast(p, /value again/)) && (await p.getAttribute('#s-value', 'aria-invalid')) === 'true', await toasts(p));
    await p.fill('#s-value', value);
    await save(p);
    await openRow(p, '/connections', `Db ${type}`);
    await p.getByRole('button', { name: 'Test connection' }).click();
    ok('Another host is refused', await toast(p, /may only be sent to db\.example\.com/), await toasts(p));
    await openRow(p, '/secrets', `Renamed ${type}`);
    await p.fill('#s-host', '127.0.0.1');
    await p.fill('#s-value', value);
    await save(p);

    await p.locator('tbody tr', { hasText: `Renamed ${type}` }).getByRole('button', { name: /^Delete/ }).click();
    await p.locator('dialog[open] button[type=submit]').click();
    ok('A used secret stays', await toast(p, /while a connection uses it/), await toasts(p));
  }, (t) => /\b(400|409)\b/.test(t));

job('refused input', async (p, ok) => {
  await addSecret(p, 'Refusal key', 'Refusal-Value-1', 'db.example.com:1433');
  const attempt = async (type, text, reason) => {
    await p.goto('/connections/new');
    await p.fill('#c-name', 'Refused');
    await p.selectOption('#c-type', type);
    await p.fill('#c-string', text);
    await p.locator('.sheet .btn.primary[type=submit]').click();
    ok(`${type}: ${reason}`, (await toast(p, reason)) && (await p.getAttribute('#c-string', 'aria-invalid')) === 'true', await toasts(p));
  };
  await attempt('SqlServer', 'Server=evil.example.net;Password={{secret:Refusal key}}', /may only be sent to db\.example\.com:1433/);
  await attempt('SqlServer', 'Server=db.example.com;Workstation ID={{secret:Refusal key}}', /complete password/);
  await attempt('PostgreSQL', 'Host=db.example.com;Password={{secret:Missing}}', /does not exist/);
  await attempt('Sqlite', 'Data Source=/tmp/none.db;Password={{secret:Refusal key}}', /does not support secrets/);
  await attempt('MySQL', 'Server=db.example.com;Password={{secret:SHOP_KEY}}', /not a connection password/);
  for (const [name, host, reason] of [['Bad host', 'user@db.example.com', /Enter a host such as db/], ['Bad host', '', /Enter a host such as db/], ['A }} b', 'db.example.com', /Remove }}/]]) {
    await p.goto('/secrets/new');
    await p.fill('#s-name', name);
    await p.selectOption('#s-type', 'ConnectionPassword');
    await p.fill('#s-value', 'Refusal-Value-1');
    await p.fill('#s-host', host);
    await p.locator('.sheet .btn.primary[type=submit]').click();
    ok(`Secret: ${reason} "${host}"`, await toast(p, reason), await toasts(p));
  }
}, (t) => /\b400\b/.test(t));

job('Azure Blob', async (p, ok) => {
  await addSecret(p, 'Key Azure', AZURE_KEY, '127.0.0.1:18338');
  await p.goto('/destinations/new');
  await p.fill('#d-name', 'Blob');
  await p.selectOption('#d-type', 'AzureBlob');
  const text = 'DefaultEndpointsProtocol=http;AccountName=devstoreaccount1;AccountKey=***;BlobEndpoint=http://127.0.0.1:18338/devstoreaccount1';
  await p.fill('#d-ConnectionString', text);
  await p.getByLabel('Insert secret').selectOption('Key Azure');
  ok('Select writes the reference', (await p.inputValue('#d-ConnectionString')).includes('AccountKey={{secret:Key Azure}};'), await p.inputValue('#d-ConnectionString'));
  await p.fill('#d-ContainerName', 'verify');
  await save(p);
  const { body: all } = await api('GET', '/api/destinations');
  const id = all.find((d) => d.name === 'Blob').id;
  const node = (id, type, config = {}) => ({ id, type, x: 0, y: 0, config });
  const nodes = [
    node('start', 'manual'),
    node('rows', 'query', { ConnectionId: server.ids.connection, Query: 'SELECT 1 AS id' }),
    node('send', 'destination', { DestinationId: id, Format: 'JSON', FileName: 'orders.json' }),
    node('get', 'fetch', { From: 'AzureBlob', Pattern: '*.json', Settings: { container: 'verify', connectionString: text.replace('***', '{{secret:Key Azure}}') } }),
  ];
  const { body: made } = await api('POST', '/api/workflows', { name: 'Blob round trip', active: true, nodes, edges: nodes.slice(1).map((n, i) => ({ from: nodes[i].id, fromPort: 'main', to: n.id, toPort: 'main' })) });
  const { body: run } = await api('POST', `/api/workflows/${made.id}/run`);
  const { body: done } = await api('GET', `/api/workflow-executions/${run.id}`);
  ok('Upload and download sign in', done.status === 'Success', JSON.stringify(done).slice(0, 1500));
  await openRow(p, '/destinations', 'Blob');
  ok('Saved text is not returned', (await p.inputValue('#d-ConnectionString')) === '');
  await p.getByRole('button', { name: 'Test connection' }).click();
  ok('Saved destination signs in', !(await toast(p, /fail|enter|error/i).then((bad) => bad && toasts(p).then((t) => /fail|enter|error/i.test(t)))), await toasts(p));
  await p.goto(`/executions/${run.id}`);
  await settle(p);
  ok('Execution opens', /Success/.test(await p.locator('.main').innerText()));
});

job('echo in run data', async (p, ok) => {
  await addSecret(p, 'Key echo', ECHO, echoHost, 'Bearer');
  const { body: secrets } = await api('GET', '/api/secrets');
  const { body: made } = await api('POST', '/api/workflows', {
    name: 'Echo', active: true, edges: [{ from: 'start', fromPort: 'main', to: 'api', toPort: 'main' }],
    nodes: [{ id: 'start', type: 'manual', x: 0, y: 0, config: {} }, { id: 'api', type: 'fetch', x: 280, y: 0, config: { From: 'Http', FullResponse: true, SecretId: secrets.find((s) => s.name === 'Key echo').id, Settings: { url: `${echoHost}/orders`, authType: 'Secret' } } }],
  });
  await p.goto(`/workflows/${made.id}`);
  await settle(p);
  await p.getByRole('button', { name: /^Run/ }).first().click();
  await p.waitForTimeout(1500);
  const { body: runs } = await api('GET', `/api/workflows/${made.id}/executions`);
  const { body: run } = await api('GET', `/api/workflow-executions/${runs[0].id}`);
  ok('Captured items hide the secret', run.status === 'Success' && JSON.stringify(run).includes('[SECRET]'), JSON.stringify(run).slice(0, 1500));
  await p.goto(`/executions/${runs[0].id}`);
  await settle(p);
  await p.goto(`/workflows/${made.id}`);
  await settle(p);
  await p.locator('.svelte-flow__node', { hasText: /fetch/i }).first().click();
  await p.waitForTimeout(300);
  const options = await p.locator('.inspector option, aside option').allInnerTexts();
  ok('Fetch does not offer connection passwords', options.some((o) => o.includes('Key echo')) && !options.some((o) => /Renamed|Key (Azure|Postgre)|Refusal/.test(o)), options.join());
});

await pool(jobs, 4);

const late = [];
for (const [w, h] of [[1440, 900], [1024, 768], [768, 1024]])
  for (const theme of ['light', 'dark'])
    for (const [path, type] of [['/secrets/new', '#s-type'], ['/connections/new', '#c-type'], ['/destinations/new', '#d-type'], ['/secrets', null]])
      late.push(async () => {
        const page = await open(admin, [w, h], theme);
        const issues = watch(page);
        const area = `${path} with secrets ${w} ${theme}`;
        await page.goto(path);
        await settle(page);
        if (type) await page.selectOption(type, { '#s-type': 'ConnectionPassword', '#c-type': 'SqlServer', '#d-type': 'AzureBlob' }[type]);
        if (type && type !== '#s-type') await page.getByLabel('Insert secret').waitFor({ timeout: 5000 }).catch(() => check(area, 'Insert secret shows', false));
        const a = await page.evaluate(inspect);
        await page.screenshot({ path: join(WORK, `secret-${path.replace(/\W+/g, '_')}-${w}-${theme}.png`) });
        check(area, 'Layout, names and contrast', !a.unnamed.length && !a.small.length && !a.contrast.length && !a.duplicates.length && a.overflow <= 0, JSON.stringify([a.unnamed, a.small, a.contrast, a.duplicates, a.overflow]));
        check(area, 'No errors', !issues.length, issues.join('\n'));
        await page.context().close();
      });
late.push(async () => {
  const page = await open(user);
  for (const path of ['/secrets', '/connections', '/destinations', `/connections/${connections.PostgreSQL}`, '/executions']) {
    await page.goto(path);
    await settle(page);
    check('role User', `${path} opens without a secret`, !leaks(await page.content()) && (await page.locator('.main').innerText()).length > 10);
  }
  await page.goto('/connections/new');
  await page.fill('#c-name', 'User steals');
  await page.selectOption('#c-type', 'PostgreSQL');
  await page.fill('#c-string', 'Host=evil.example.net;Password={{secret:Renamed PostgreSQL}}');
  await page.getByRole('button', { name: 'Test connection' }).click();
  check('role User', 'A secret cannot be sent to another server', await toast(page, /may only be sent to 127\.0\.0\.1/), await toasts(page));
  await page.context().close();
});
late.push(async () => {
  const page = await open(admin);
  await page.goto('/connections/new');
  await page.selectOption('#c-type', 'SqlServer');
  await page.goto('/admin/mcp');
  const wide = page.locator('label.rule', { hasText: 'Add preferences' });
  const box = await wide.boundingBox();
  const centers = [];
  for (const x of [box.x + 60, box.x + box.width - 60]) {
    await page.mouse.move(x, box.y + box.height / 2);
    await page.waitForTimeout(200);
    const tip = await page.locator('[role=tooltip]:visible').boundingBox();
    centers.push(Math.abs(tip.x + tip.width / 2 - x));
  }
  check('tooltip', 'A wide row shows the tooltip near the pointer', Math.max(...centers) < 150, centers.join());
  await page.goto('/connections/new');
  await page.selectOption('#c-type', 'SqlServer');
  await page.getByRole('button', { name: 'Insert example' }).focus();
  await page.keyboard.press('Enter');
  await page.keyboard.press('Tab');
  const focused = await page.evaluate(() => document.activeElement.getAttribute('aria-label'));
  await page.keyboard.type('Refusal');
  await page.keyboard.press('Enter');
  check('keyboard', 'Insert secret works without a mouse', focused === 'Insert secret' && (await page.inputValue('#c-string')).includes('{{secret:Refusal key}}'), `${focused} ${await page.inputValue('#c-string')}`);
  await page.context().close();
});
late.push(async () => {
  const page = await open(admin);
  await page.route('**/api/secrets', (r) => r.fulfill({ status: 500, contentType: 'application/json', body: '{"error":"Verify failure"}' }));
  await page.goto('/connections/new');
  await settle(page);
  check('secrets API 500', 'The connection form stays usable', (await page.locator('#c-string').isVisible()) && !(await page.getByLabel('Insert secret').count()));
  await page.context().close();
});
late.push(async () => {
  const { body: settings } = await api('GET', '/api/admin/mcp');
  await api('PUT', '/api/admin/mcp', { ...settings, enabled: true, allowDrafts: true });
  const { body: key } = await api('POST', '/api/admin/api-keys', { name: 'Secret scan', permissions: '{"mcp":"write"}' });
  let session;
  const rpc = async (method, params, id = 1) => {
    const res = await fetch(`${server.base}/mcp`, { method: 'POST', headers: { Authorization: `Bearer ${key.apiKey}`, 'Content-Type': 'application/json', Accept: 'application/json, text/event-stream', ...(session && { 'Mcp-Session-Id': session }) }, body: JSON.stringify({ jsonrpc: '2.0', ...(id && { id }), method, params }) });
    session ??= res.headers.get('mcp-session-id');
    const text = await res.text();
    check('MCP', `${method} ${params?.name ?? ''} has no secret`, res.ok && !leaks(text), `${res.status} ${text.slice(0, 600)}`);
    return text;
  };
  const call = async (name, args = {}) => {
    const text = await rpc('tools/call', { name, arguments: args });
    const body = JSON.parse(text.split('\n').find((l) => l.startsWith('data:'))?.slice(5) ?? text);
    const content = body.result?.content?.[0]?.text ?? JSON.stringify(body);
    try { return JSON.parse(content); } catch { return content; }
  };
  await rpc('initialize', { protocolVersion: '2025-06-18', capabilities: {}, clientInfo: { name: 'verify', version: '1' } });
  await rpc('notifications/initialized', undefined, 0);
  const listed = await call('list_resources');
  check('MCP', 'Secrets are listed by name', JSON.stringify(listed).includes('Renamed PostgreSQL'), JSON.stringify(listed).slice(0, 500));
  const draft = { name: 'MCP secret draft', nodes: [{ id: 'start', type: 'manual', config: {} }, { id: 'rows', type: 'query', config: { ConnectionId: connections.PostgreSQL, Query: 'SELECT current_user AS name, current_query() AS sql' } }], edges: [{ from: 'start', to: 'rows' }] };
  const made = await call('create_workflow_draft', { draft });
  await call('test_step', { workflowId: made.id, stepId: 'rows' });
  const run = await call('run_workflow', { workflowId: made.id, triggerId: 'start' });
  check('MCP', 'A run signs in with the secret', run.status === 'Success', JSON.stringify(run));
  await call('get_workflow', { workflowId: made.id });
  await call('get_execution', { executionId: run.executionId });
});
await pool(late, 8);
for (const path of ['/api/connections', '/api/secrets', '/api/destinations', '/api/workflows', '/api/workflow-executions', '/api/admin/audit-logs', '/api/admin/logs']) await api('GET', path);

const files = [join(WORK, 'ui', 'console.log'), ...['data', 'app'].flatMap((d) => readdirSync(join(WORK, 'ui', d), { recursive: true, withFileTypes: true }).filter((f) => f.isFile() && /\.(log|db|db-wal|json|txt)$/.test(f.name)).map((f) => join(f.parentPath, f.name)))];
for (const file of files) check('files', `${file.replace(WORK, '')} has no secret`, !leaks(readFileSync(file, 'latin1')), file);
check('responses', 'Every response was searched', bodies > 100, bodies);

echo.close();
await browser.close();
const failed = results.filter((r) => !r.pass);
writeFileSync(join(WORK, 'secrets-report.json'), JSON.stringify({ total: results.length, failed: failed.length, results }, null, 1));
console.log(`${results.length - failed.length} of ${results.length} passed in ${((Date.now() - started) / 1000).toFixed(0)} s, ${bodies} responses, ${files.length} files`);
process.exit(failed.length ? 1 : 0);
