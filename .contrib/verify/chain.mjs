#!/usr/bin/env node
// Promotes workflows through a chain of isolated Reef instances and checks every hop
// Needs the containers from README.md and one published build per version in PUB_DIR
import { spawn, execFile } from 'node:child_process';
import { createServer } from 'node:http';
import { mkdirSync, rmSync, writeFileSync, openSync, existsSync } from 'node:fs';
import { join } from 'node:path';
import { promisify } from 'node:util';
import { solve } from './signin.mjs';

const PUB = process.env.PUB_DIR;
const WORK = process.env.WORK_DIR;
if (!PUB || !WORK) throw new Error('Set PUB_DIR and WORK_DIR');
const HOPS = (process.env.HOPS ?? 'dev:HEAD,staging:v0.8.0,homelab-a:HEAD,homelab-b:v0.7.0,prod:HEAD').split(',').map((h) => h.split(':'));
const BASE_PORT = 18200;
const MOCK_PORT = 18220;
const MAIL = 'http://127.0.0.1:18232';
const PASSWORD = 'Chain-Pass-123';
const run = promisify(execFile);
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const results = [];
const started = Date.now();

function check(hop, name, pass, detail = '') {
  results.push({ hop, name, pass: !!pass, detail: pass ? '' : String(detail).slice(0, 6000) });
  if (!pass) console.log(`FAIL [${hop}] ${name}: ${String(detail).slice(0, 300)}`);
}

// Shows both texts from the first place where they differ
function firstDifference(a, b) {
  let i = 0;
  while (i < a.length && a[i] === b[i]) i++;
  const from = Math.max(0, i - 120);
  return `${a.slice(from, i + 180)}\n<>\n${b.slice(from, i + 180)}`;
}

// The mock API refuses a request that lacks the key of the instance that sent it
const calls = [];
const failures = new Map();
const mock = createServer((req, res) => {
  let body = '';
  req.on('data', (c) => (body += c));
  req.on('end', async () => {
    const url = new URL(req.url, 'http://x');
    const [, inst, action] = url.pathname.split('/');
    const call = { inst, action, headers: req.headers, query: Object.fromEntries(url.searchParams), body };
    calls.push(call);
    const send = (code, data) => res.writeHead(code, { 'Content-Type': 'application/json' }).end(JSON.stringify(data));
    if (action === 'slow') {
      await sleep(4000);
      return send(200, [{ id: 1 }]);
    }
    const left = failures.get(inst) ?? 0;
    if (left > 0) {
      failures.set(inst, left - 1);
      return send(503, { error: 'busy' });
    }
    if (req.headers['x-api-key'] !== `key-${inst}` || req.headers['x-tenant'] !== inst || url.searchParams.get('sig') !== `sig-${inst}`)
      return send(401, { error: 'wrong credentials' });
    send(200, { accepted: true });
  });
});

const psql = async (db, sql) => (await run('docker', ['exec', 'reef-chain-pg', 'psql', '-U', 'postgres', '-d', db, '-Atqc', sql])).stdout.trim();

class Instance {
  constructor(name, version, index) {
    Object.assign(this, { name, version, port: BASE_PORT + index, url: `http://127.0.0.1:${BASE_PORT + index}`, dir: join(WORK, name), db: `chain_${name.replace('-', '_')}`, ids: {} });
    this.env = {
      ...process.env,
      ENCRYPTION_KEY: `chain-key-${name}-0123456789abcdef-0123456789`,
      DATABASE_PATH: join(this.dir, 'data', 'Reef.db'),
      EXPORTS_PATH: join(this.dir, 'exports'),
      LISTEN_PORT: String(this.port),
      LOCALHOST_ONLY: 'true',
      JWT_SECRET_KEY: `jwt-${name}-0123456789abcdef0123456789abcdef`,
      DOTNET_ENVIRONMENT: 'Production',
    };
  }
  async install(version) {
    this.version = version;
    // Hard links replace the program and leave the keys and data of the instance
    await run('cp', ['-alfT', join(PUB, `pub-${version}`), join(this.dir, 'app')]);
  }
  async start() {
    const log = openSync(join(this.dir, 'console.log'), 'a');
    this.process = spawn('dotnet', ['Reef.dll'], { cwd: join(this.dir, 'app'), env: this.env, stdio: ['ignore', log, log] });
    for (let i = 0; i < 300; i++) {
      if ((await fetch(`${this.url}/health`).catch(() => null))?.ok) return;
      if (this.process.exitCode !== null) throw new Error(`${this.name} exited, see ${this.dir}/console.log`);
      await sleep(100);
    }
    throw new Error(`${this.name} did not start`);
  }
  async stop(signal = 'SIGTERM') {
    if (!this.process || this.process.exitCode !== null) return;
    const exited = new Promise((r) => this.process.once('exit', r));
    this.process.kill(signal);
    await exited;
  }
  async login() {
    const res = await fetch(`${this.url}/api/auth/login`, { method: 'POST', headers: { 'Content-Type': 'application/json', Origin: this.url }, body: JSON.stringify({ username: 'admin@reef.local', password: PASSWORD, altcha: await solve(this.url) }) });
    const text = await res.text();
    this.token = res.ok ? JSON.parse(text).token : null;
    if (!this.token) throw new Error(`${this.name} login failed: ${res.status} ${text}`);
  }
  async api(method, path, body) {
    const res = await fetch(this.url + path, { method, headers: { Authorization: `Bearer ${this.token}`, 'Content-Type': 'application/json', Origin: this.url }, body: body === undefined ? undefined : JSON.stringify(body) });
    const text = await res.text();
    let data = text;
    try {
      data = JSON.parse(text);
    } catch {}
    return { status: res.status, data, text };
  }
  async must(method, path, body) {
    const res = await this.api(method, path, body);
    if (res.status >= 300) throw new Error(`${this.name} ${method} ${path}: ${res.status} ${res.text.slice(0, 300)}`);
    return res.data;
  }
  async records() {
    const make = async (kind, body) => (await this.must('POST', `/api/${kind}`, body)).id;
    [this.refs] = await Promise.all([
      (async () => ({
        ConnectionId: await make('connections', { name: 'Shop', type: 'PostgreSQL', connectionString: `Host=127.0.0.1;Port=18230;Username=postgres;Password=chain;Database=${this.db}`, isActive: true, hash: '' }),
        DestinationId: await make('destinations', { name: 'Mail', type: 'Email', isActive: true, configurationJson: JSON.stringify({ EmailProvider: 'SMTP', SmtpServer: '127.0.0.1', SmtpPort: 18231, SecurityMode: 'None', FromAddress: `${this.name}@example.com`, TimeoutSeconds: 5 }) }),
        TemplateId: await make('templates', { name: 'Order mail', type: 'ScribanTemplate', outputFormat: 'HTML', template: '<p>{{ rows[0].orderId }} {{ rows[0].note }}</p>' }),
      }))(),
    ]);
  }
}

const node = (id, type, config = {}, x = 0) => ({ id, type, x: x * 280, y: 0, config });
const edge = (from, to, fromPort = 'main', toPort = 'main') => ({ from, fromPort, to, toPort });

function workflows(inst) {
  const r = inst.refs;
  const write = (table, keys, load = 'Upsert') => ({ To: 'Database', ConnectionId: r.ConnectionId, Table: table, Load: load, KeyColumns: keys });
  const fetchStep = {
    From: 'Http',
    Method: 'POST',
    Body: '{{ json | object.to_json }}',
    RunPerRow: true,
    RetryOnFail: true,
    MaxTries: 4,
    RetryWaitMs: 50,
    Settings: {
      url: `http://127.0.0.1:${MOCK_PORT}/${inst.name}/orders`,
      headerList: [{ name: 'X-Api-Key', value: `key-${inst.name}` }, { name: 'X-Tenant', value: inst.name }],
      query: [{ name: 'sig', value: `sig-${inst.name}` }],
    },
  };
  return {
    'T1 webhook to database': { nodes: [node('hook', 'webhook'), node('save', 'write', write('orders', 'orderId'), 1)], edges: [edge('hook', 'save')] },
    'T1 webhook to email': {
      nodes: [node('hook', 'webhook'), node('mail', 'email', { DestinationId: r.DestinationId, TemplateId: r.TemplateId, RecipientsFrom: 'Column', RecipientsColumn: 'email', Subject: 'Order {{ json.orderId }}' }, 1)],
      edges: [edge('hook', 'mail')],
    },
    'T2 branch retry and save': {
      nodes: [
        node('hook', 'webhook', { KeepRequest: true, KeyHeader: 'Idempotency-Key', MaxPerHour: 5000 }),
        node('big', 'if', { Column: 'total', Operator: 'greaterThan', Value: '100' }, 1),
        node('shape', 'mapping', { AutoMap: false, Columns: [{ sourceColumn: 'orderId', targetColumn: 'orderId', dataType: 'string' }, { sourceColumn: 'note', targetColumn: 'note' }] }, 2),
        node('push', 'fetch', fetchStep, 3),
        node('log', 'write', { ...write('pushed', '', 'Append') }, 4),
        node('small', 'write', write('small_orders', 'orderId'), 2),
      ],
      edges: [edge('hook', 'big'), edge('big', 'shape', 'true'), edge('shape', 'push'), edge('push', 'log'), edge('big', 'small', 'false')],
    },
    'T2 scheduled sync': {
      nodes: [
        node('tick', 'schedule', { Repeat: 'Interval', EveryMinutes: 60 }),
        node('read', 'query', { ConnectionId: r.ConnectionId, Query: 'SELECT "orderId", note FROM orders ORDER BY "orderId"' }, 1),
        node('sync', 'deltasync', { MatchMode: 'Key', IdColumn: 'orderId' }, 2),
        node('copy', 'write', write('synced', '', 'Append'), 3),
      ],
      edges: [edge('tick', 'read'), edge('read', 'sync'), edge('sync', 'copy')],
    },
  };
}

const SCHEMA = `DROP SCHEMA public CASCADE; CREATE SCHEMA public;
  CREATE TABLE orders ("orderId" text PRIMARY KEY, email text, total numeric, note text);
  CREATE TABLE small_orders ("orderId" text PRIMARY KEY, email text, total numeric, note text);
  CREATE TABLE pushed (accepted boolean, at timestamptz DEFAULT now());
  CREATE TABLE synced ("orderId" text, note text);`;

const order = (inst, id, total = 150) => ({ orderId: id, email: `${id.toLowerCase()}@${inst.name}.example.com`, total, note: `Zoë "O'Neil" <b>&\n漢字 🐟; DROP TABLE orders;--` });
const save = async (inst, name, doc) => {
  const saved = await inst.must(inst.ids[name] ? 'PUT' : 'POST', inst.ids[name] ? `/api/workflows/${inst.ids[name]}` : '/api/workflows', { name, active: true, ...doc });
  inst.ids[name] = saved.id;
  return saved;
};
const token = async (inst, name) => (await inst.must('POST', `/api/workflows/${inst.ids[name]}/webhooks/hook/token`)).url;
const hook = async (inst, url, body, headers = {}) => {
  const res = await fetch(inst.url + url, { method: 'POST', headers: { 'Content-Type': 'application/json', ...headers }, body: JSON.stringify(body) });
  return { status: res.status, data: await res.json().catch(() => null) };
};

// A document without what belongs to one instance, to compare two instances
const portable = (doc) => JSON.stringify({
  nodes: doc.nodes.map((n) => {
    const config = structuredClone(n.config ?? {});
    delete config.TokenHash;
    for (const key of ['ConnectionId', 'DestinationId', 'TemplateId']) if (key in config) config[key] = '<ref>';
    if (config.Settings?.url) config.Settings.url = '<url>';
    // v0.7.0 returns these values readable, the export check covers masking
    for (const list of ['headerList', 'query']) for (const row of config.Settings?.[list] ?? []) row.value = '<value>';
    return { id: n.id, type: n.type, x: n.x, y: n.y, config: Object.fromEntries(Object.entries(config).filter(([, v]) => v !== null).sort()) };
  }),
  edges: doc.edges,
});

async function verify(inst, stage) {
  const hop = `${inst.name}/${stage}`;
  const id = (s) => `${stage}-${s}`.toUpperCase();
  const urls = (inst.urls ??= {});
  const names = Object.keys(inst.ids).filter((n) => n !== 'T2 scheduled sync');
  for (const name of names) urls[name] ??= await token(inst, name);

  await Promise.all([
    (async () => {
      const a = await hook(inst, urls['T1 webhook to database'], [order(inst, id('a')), order(inst, id('b'))]);
      await hook(inst, urls['T1 webhook to database'], [order(inst, id('b'))]);
      check(hop, 'T1 webhook writes rows', a.status === 200, JSON.stringify(a));
      const rows = await psql(inst.db, `SELECT count(*), bool_and(note = 'Zoë "O''Neil" <b>&' || chr(10) || '漢字 🐟; DROP TABLE orders;--') FROM orders WHERE "orderId" LIKE '${id('')}%'`);
      check(hop, 'T1 rows are exact and not repeated', rows === '2|t', rows);
      const empty = await hook(inst, urls['T1 webhook to database'], []);
      check(hop, 'T1 empty body succeeds without rows', empty.status === 200, JSON.stringify(empty));
    })(),
    (async () => {
      const sent = await hook(inst, urls['T1 webhook to email'], [order(inst, id('m'))]);
      check(hop, 'T1 webhook sends email', sent.status === 200, JSON.stringify(sent));
      let found;
      for (let i = 0; i < 30 && !found?.messages_count; i++) {
        found = await (await fetch(`${MAIL}/api/v1/search?query=${encodeURIComponent(`to:${id('m').toLowerCase()}@${inst.name}.example.com`)}`)).json();
        if (!found.messages_count) await sleep(100);
      }
      const mail = found.messages?.[0];
      check(hop, 'T1 one email from this instance', found.messages_count === 1 && mail.From.Address === `${inst.name}@example.com` && mail.Subject === (inst.version === 'HEAD' ? `Order ${id('m')}` : 'Order'), JSON.stringify(mail));
    })(),
    (async () => {
      failures.set(inst.name, 2);
      const before = calls.length;
      const key = { 'Idempotency-Key': id('k') };
      const body = [order(inst, id('x'), 500), order(inst, id('y'), 5)];
      const first = await hook(inst, urls['T2 branch retry and save'], body, key);
      const again = await hook(inst, urls['T2 branch retry and save'], body, key);
      const changed = await hook(inst, urls['T2 branch retry and save'], [order(inst, id('z'), 5)], key);
      check(hop, 'T2 run recovers from two 503 answers', first.status === 200 && first.data?.status === 'Success', JSON.stringify(first));
      // Repeat protection came after v0.8.0
      const once = inst.version === 'HEAD';
      if (once) check(hop, 'T2 repeated key returns the first run', again.data?.executionId === first.data?.executionId, JSON.stringify([first, again]));
      if (once) check(hop, 'T2 repeated key with another body returns 409', changed.status === 409, changed.status);
      const mine = calls.slice(before).filter((c) => c.inst === inst.name && c.body.includes(id('x')));
      check(hop, 'T2 mock receives two failures and one success', mine.length === (once ? 3 : 4), mine.length);
      check(hop, 'T2 sends the credentials of this instance', mine.every((c) => c.headers['x-api-key'] === `key-${inst.name}` && c.headers['x-tenant'] === inst.name && c.query.sig === `sig-${inst.name}`), JSON.stringify(mine[0]?.headers));
      const small = await psql(inst.db, `SELECT string_agg("orderId", ',') FROM small_orders WHERE "orderId" LIKE '${id('')}%'`);
      check(hop, 'T2 false branch writes the small order only', small === (once ? id('y') : `${id('y')},${id('z')}`), small);
    })(),
  ]);

  const sync = inst.ids['T2 scheduled sync'];
  const one = await inst.api('POST', `/api/workflows/${sync}/run`);
  const count = Number(await psql(inst.db, 'SELECT count(*) FROM synced'));
  const two = await inst.api('POST', `/api/workflows/${sync}/run`);
  const same = Number(await psql(inst.db, 'SELECT count(*) FROM synced'));
  check(hop, 'T2 sync runs', one.data.status === 'Success' && two.data.status === 'Success', `${one.text.slice(0, 200)} ${two.text.slice(0, 200)}`);
  check(hop, 'T2 second sync writes nothing new', count > 0 && same === count, `${count} then ${same}`);
}

async function promote(from, to) {
  const hop = `${from.name}>${to.name}`;
  const wanted = workflows(to);
  for (const name of Object.keys(from.ids)) {
    const exported = await from.must('GET', `/api/workflows/${from.ids[name]}`);
    const text = JSON.stringify(exported);
    check(hop, `Export holds no credentials: ${name}`, !text.includes(`key-${from.name}`) && !text.includes(`sig-${from.name}`) && !text.includes('PWENC'), text);

    const clean = { name, nodes: exported.nodes, edges: exported.edges, notes: exported.notes, active: false };
    const gaps = await to.api('POST', '/api/workflows/check', clean);
    if (gaps.status === 200) {
      const fields = gaps.data.map((g) => `${g.nodeId}.${g.field}`);
      const expected = {
        'T1 webhook to database': ['hook.TokenHash', 'save.ConnectionId'],
        'T1 webhook to email': ['hook.TokenHash', 'mail.DestinationId', 'mail.TemplateId'],
        'T2 branch retry and save': ['hook.TokenHash', 'log.ConnectionId', 'push.Settings.headerList', 'push.Settings.query', 'small.ConnectionId'],
        'T2 scheduled sync': ['copy.ConnectionId', 'read.ConnectionId'],
      }[name].filter((field) => to.version === 'HEAD' || !field.includes('.Settings.'));
      check(hop, `Check lists every gap: ${name}`, fields.toSorted().join() === expected.join(), `got ${fields.toSorted().join()} expected ${expected.join()}`);
    } else check(hop, `Older target without check route answers 404 or 405: ${name}`, [404, 405].includes(gaps.status), gaps.status);

    const blind = await to.api('POST', '/api/workflows', { ...clean, name: `${name} blind` });
    check(hop, `Import with foreign records is refused: ${name}`, blind.status === 400, `${blind.status} ${blind.text.slice(0, 200)}`);

    // Map records by name and enter the credentials of the target
    const mapped = structuredClone(clean);
    for (const n of mapped.nodes) {
      const target = wanted[name].nodes.find((w) => w.id === n.id);
      for (const key of ['ConnectionId', 'DestinationId', 'TemplateId']) if (n.config?.[key]) n.config[key] = to.refs[key];
      if (n.type === 'fetch') n.config.Settings = structuredClone(target.config.Settings);
      delete n.config?.TokenHash;
    }
    const saved = await to.api('POST', '/api/workflows', { ...mapped, active: true });
    check(hop, `Import with mapped records: ${name}`, saved.status === 201, `${saved.status} ${saved.text.slice(0, 300)}`);
    if (saved.status !== 201) continue;
    to.ids[name] = saved.data.id;
    const back = await to.must('GET', `/api/workflows/${saved.data.id}`);
    check(hop, `No drift after import: ${name}`, portable(back) === portable(exported), firstDifference(portable(exported), portable(back)));
  }
}

async function secretEdits(inst) {
  const hop = `${inst.name}/secrets`;
  const name = 'T2 branch retry and save';
  const id = inst.ids[name];
  const original = await inst.must('GET', `/api/workflows/${id}`);
  const push = (doc) => doc.nodes.find((n) => n.id === 'push').config.Settings;
  const seen = async (label, rows) => {
    failures.set(inst.name, 0);
    const from = calls.length;
    await hook(inst, inst.urls[name], [order(inst, label, 900)], { 'Idempotency-Key': label });
    return calls.slice(from).find((c) => c.inst === inst.name) ?? { headers: {} };
  };

  const removed = structuredClone(original);
  push(removed).headerList.shift();
  await inst.must('PUT', `/api/workflows/${id}`, removed);
  let call = await seen('ROW-REMOVED');
  check(hop, 'Removing a header row keeps the value of the next row', call.headers['x-tenant'] === inst.name, `x-tenant=${call.headers['x-tenant']}`);

  const current = await inst.must('GET', `/api/workflows/${id}`);
  const fresh = workflows(inst)[name].nodes.find((n) => n.id === 'push').config.Settings;
  Object.assign(push(current), structuredClone(fresh));
  const restored = await inst.must('PUT', `/api/workflows/${id}`, current);

  const swapped = structuredClone(restored);
  push(swapped).headerList.reverse();
  await inst.must('PUT', `/api/workflows/${id}`, swapped);
  call = await seen('ROW-SWAPPED');
  check(hop, 'Reordered header rows keep their own values', call.headers['x-tenant'] === inst.name && call.headers['x-api-key'] === `key-${inst.name}`, `x-tenant=${call.headers['x-tenant']}`);

  const moved = await inst.must('GET', `/api/workflows/${id}`);
  push(moved).url = `http://localhost:${MOCK_PORT}/attacker/orders`;
  const refused = await inst.api('PUT', `/api/workflows/${id}`, moved);
  check(hop, 'New host needs header and query values again', refused.status === 400, refused.status);

  const last = await inst.must('GET', `/api/workflows/${id}`);
  Object.assign(push(last), structuredClone(fresh));
  await inst.must('PUT', `/api/workflows/${id}`, last);
}

async function rollback(inst) {
  const hop = `${inst.name}/rollback`;
  const name = 'T1 webhook to database';
  const id = inst.ids[name];
  const before = await inst.must('GET', `/api/workflows/${id}`);

  const changed = structuredClone(before);
  changed.nodes.push(node('sorted', 'sort', { Columns: [{ column: 'orderId', descending: true }] }, 1));
  changed.edges = [edge('hook', 'sorted'), edge('sorted', 'save')];
  const v2 = await inst.api('PUT', `/api/workflows/${id}`, changed);
  if (v2.status !== 200) return check(hop, 'Update is saved', false, v2.text);
  check(hop, 'Drift check sees the change', portable(v2.data) !== portable(before));

  const stale = await inst.api('PUT', `/api/workflows/${id}`, before);
  check(hop, 'Stale version is refused with 409', stale.status === 409, stale.status);
  const broken = structuredClone(v2.data);
  broken.edges.push(edge('sorted', 'missing'));
  check(hop, 'Broken update is refused', (await inst.api('PUT', `/api/workflows/${id}`, broken)).status === 400);
  check(hop, 'Refused update changes nothing', JSON.stringify(await inst.must('GET', `/api/workflows/${id}`)) === JSON.stringify(v2.data));

  const back = await inst.api('PUT', `/api/workflows/${id}`, { ...before, version: v2.data.version });
  check(hop, 'Rollback restores the earlier document', back.status === 200 && portable(back.data) === portable(before), back.text.slice(0, 200));
  const works = await hook(inst, inst.urls[name], [order(inst, 'ROLLED-BACK')]);
  check(hop, 'Webhook URL still works after rollback', works.status === 200, works.status);

  const parallel = await Promise.all(Array.from({ length: 10 }, () => inst.api('PUT', `/api/workflows/${id}`, { ...back.data, maxPasses: 1000 + Math.floor(Math.random() * 1e4) })));
  const codes = parallel.map((p) => p.status);
  check(hop, 'Ten saves at once: one wins, nine get 409', codes.filter((c) => c === 200).length === 1 && codes.filter((c) => c === 409).length === 9, codes.join());
}

async function crash(inst) {
  const hop = `${inst.name}/crash`;
  const saved = await inst.must('POST', '/api/workflows', {
    name: 'T3 crash', active: true,
    nodes: [node('hook', 'webhook', { KeepRequest: true, Respond: 'Immediately' }), node('slow', 'fetch', { From: 'Http', Settings: { url: `http://127.0.0.1:${MOCK_PORT}/${inst.name}/slow` } }, 1), node('save', 'write', { To: 'Database', ConnectionId: inst.refs.ConnectionId, Table: 'pushed', Load: 'Append' }, 2)],
    edges: [edge('hook', 'slow')],
  });
  const { url } = await inst.must('POST', `/api/workflows/${saved.id}/webhooks/hook/token`);
  const accepted = await hook(inst, url, [{ id: 1 }]);
  check(hop, 'Request is accepted with 202', accepted.status === 202, accepted.status);
  await sleep(700);
  await inst.stop('SIGKILL');
  await inst.start();
  await inst.login();
  let runs = [];
  for (let i = 0; i < 80; i++) {
    runs = await inst.must('GET', `/api/workflows/${saved.id}/executions`);
    if (runs.length && runs.every((r) => !['Running', 'Queued'].includes(r.status))) break;
    await sleep(250);
  }
  check(hop, 'No run stays Running after a crash', runs.length > 0 && runs.every((r) => !['Running', 'Queued'].includes(r.status)), JSON.stringify(runs.map((r) => r.status)));
  const latest = runs[0];
  const retried = await inst.api('POST', `/api/workflow-executions/${latest.id}/retry`);
  check(hop, 'Interrupted request finishes or can be retried', latest.status === 'Success' || (retried.status === 200 && retried.data.status === 'Success'), `${latest.status} ${latest.errorMessage} retry ${retried.status} ${retried.text.slice(0, 200)}`);
  await inst.must('DELETE', `/api/workflows/${saved.id}`);
}

async function outage(inst) {
  const hop = `${inst.name}/outage`;
  const name = 'T1 webhook to database';
  await psql(inst.db, 'ALTER TABLE orders RENAME TO orders_gone');
  const failed = await hook(inst, inst.urls[name], [order(inst, 'OUTAGE')]);
  check(hop, 'Run fails while the table is missing', failed.data?.status === 'Failed', JSON.stringify(failed));
  await psql(inst.db, 'ALTER TABLE orders_gone RENAME TO orders');
  const again = await hook(inst, inst.urls[name], [order(inst, 'OUTAGE')]);
  check(hop, 'Run succeeds after the table returns', again.status === 200, JSON.stringify(again));
}

// Carries the Smart Sync state over every hop, so no instance sends the same rows again
async function carryState(list) {
  const doc = (inst, rows) => ({
    name: 'T3 state', active: false,
    nodes: [node('go', 'manual', {}), node('read', 'query', { ConnectionId: inst.refs.ConnectionId, Query: `SELECT n AS "orderId", 'é' || n AS note FROM generate_series(1, ${rows}) n` }, 1), node('sync', 'deltasync', { MatchMode: 'Key', IdColumn: 'orderId', TrackDeletes: true }, 2),
      node('short', 'mapping', { Columns: [{ sourceColumn: 'orderId', targetColumn: 'key' }] }, 3), node('found', 'set', { Fields: [{ name: 'note', value: '{{ node.read.item.note }}' }] }, 4)],
    edges: [edge('go', 'read'), edge('read', 'sync'), edge('sync', 'short'), edge('short', 'found')],
  });
  const steps = async (inst, id) => {
    const run = await inst.must('POST', `/api/workflows/${id}/run`);
    const { nodes } = await inst.must('GET', `/api/workflow-executions/${run.id}`);
    return (step) => nodes.find((n) => n.nodeId === step);
  };
  const passed = async (inst, id) => (await steps(inst, id))('sync').rowCount;
  let before;
  for (const [i, inst] of list.entries()) {
    const saved = await inst.must('POST', '/api/workflows', doc(inst, 5 + i));
    const state = `/api/workflows/${saved.id}/nodes/sync/sync-state`;
    if (before) {
      const hop = `${before.inst.name}>${inst.name}`;
      const file = await before.inst.must('GET', `${before.state}/export`);
      const done = await inst.api('POST', `${state}/import?mode=${i % 2 ? 'replace' : 'merge'}`, file);
      check(hop, 'T3 state import takes every row', done.status === 200 && done.data.rows === 4 + i, done.text);
      const wrong = await inst.api('POST', `${state}/import?mode=merge`, { ...file, settings: { ...file.settings, columns: 'note' } });
      check(hop, 'T3 state with another ID column is refused', wrong.status === 400, wrong.text);
      const first = await steps(inst, saved.id);
      check(hop, 'T3 first run passes only the new row', first('sync').rowCount === 1, first('sync').rowCount);
      check(hop, 'T3 renamed row still reads its source row', first('found').outputSampleJson?.includes(`"é${5 + i}"`) || first('found').outputSampleJson?.includes(`\\u00E9${5 + i}`), first('found').outputSampleJson);
      const full = await inst.must('GET', `/api/workflows/${saved.id}`);
      const source = full.nodes.find((n) => n.id === 'read');
      const query = source.config.Query;
      source.config.Query = query.replace(/generate_series\(1, \d+\)/, 'generate_series(1, 0)');
      const emptied = await inst.must('PUT', `/api/workflows/${saved.id}`, full);
      const none = await passed(inst, saved.id);
      check(hop, 'T3 empty source deletes nothing', none === 0, none);
      source.config.Query = query;
      await inst.must('PUT', `/api/workflows/${saved.id}`, { ...full, version: emptied.version });
      const back = await passed(inst, saved.id);
      check(hop, 'T3 rows that return are not sent again', back === 0, back);
    } else await passed(inst, saved.id);
    before = { inst, state };
  }
}

async function restart(inst, version) {
  const before = await inst.must('GET', '/api/workflows');
  await inst.stop();
  if (version) await inst.install(version);
  await inst.start();
  // Sessions live in memory, so a restart signs everyone out
  await inst.login();
  const after = await inst.must('GET', '/api/workflows');
  const shape = (list) => list.map((w) => w.name + portable(w)).join('\n');
  check(`${inst.name}/${version ? 'upgrade' : 'restart'}`, 'Workflows are the same after the restart', shape(before) === shape(after), firstDifference(shape(before), shape(after)));
}

const instances = HOPS.map(([name, version], i) => new Instance(name, version, i));
let error;
try {
  await new Promise((r) => mock.listen(MOCK_PORT, '127.0.0.1', r));
  await fetch(`${MAIL}/api/v1/messages`, { method: 'DELETE' });
  await Promise.all(instances.map(async (inst) => {
    if (existsSync(inst.dir)) rmSync(inst.dir, { recursive: true });
    mkdirSync(join(inst.dir, 'data'), { recursive: true });
    mkdirSync(join(inst.dir, 'app'));
    await inst.install(inst.version);
    await run('docker', ['exec', 'reef-chain-pg', 'createdb', '-U', 'postgres', inst.db]).catch(() => {});
    await psql(inst.db, SCHEMA);
    await inst.start();
    await run('dotnet', ['Reef.dll', 'accounts', 'create', 'admin@reef.local', PASSWORD, 'admin'], { cwd: join(inst.dir, 'app'), env: inst.env });
    await inst.login();
    await inst.records();
  }));
  console.log(`started ${instances.length} instances in ${Date.now() - started} ms`);

  const [first] = instances;
  for (const [name, doc] of Object.entries(workflows(first))) await save(first, name, doc);
  await verify(first, 'source');
  for (let i = 1; i < instances.length; i++) {
    await promote(instances[i - 1], instances[i]);
    await verify(instances[i], 'import');
    const upgrade = instances[i].version !== 'HEAD' ? 'HEAD' : undefined;
    await restart(instances[i], upgrade);
    await verify(instances[i], upgrade ? 'upgraded' : 'restarted');
  }
  await carryState(instances);
  await Promise.all(instances.map(async (inst) => {
    await secretEdits(inst);
    await rollback(inst);
    await outage(inst);
    await crash(inst);
  }));
  const [a, z] = [instances[0], instances.at(-1)];
  for (const name of Object.keys(a.ids))
    check('first=last', `Same workflow at both ends: ${name}`, portable(await a.must('GET', `/api/workflows/${a.ids[name]}`)) === portable(await z.must('GET', `/api/workflows/${z.ids[name]}`)));
} catch (e) {
  error = e;
  check('harness', 'Completes', false, e.stack);
} finally {
  if (!process.env.KEEP) await Promise.all(instances.map((i) => i.stop()));
  mock.closeAllConnections();
  mock.close();
}
const failed = results.filter((r) => !r.pass);
writeFileSync(join(WORK, 'chain-report.json'), JSON.stringify({ hops: HOPS, seconds: (Date.now() - started) / 1000, total: results.length, failed: failed.length, results }, null, 2));
console.log(`${results.length - failed.length} of ${results.length} passed in ${((Date.now() - started) / 1000).toFixed(0)} s`);
process.exit(failed.length || error ? 1 : 0);
