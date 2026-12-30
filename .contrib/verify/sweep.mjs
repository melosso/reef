#!/usr/bin/env node
// Uses every control on every route once, and opens the settings of every step type
import { writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { check, chromium, pool, results, server, settle, signIn, watch } from './browser.mjs';
import { inspect } from './inspect.mjs';
import { ROUTES } from './routes.mjs';

const started = Date.now();
const browser = await chromium.launch();
const admin = await signIn(browser, 'admin@reef.local');
const CONTROLS = 'a[href],button,input,select,textarea,[role=button],[role=tab],[role=menuitem],[contenteditable=true]';
const SHELL = ['Reef', 'New workflow', 'Search or run a command', 'Overview', 'Inbox', 'Collapse sidebar', 'Expand sidebar', 'Admin', 'Account menu', 'Go back'];
const used = {};
const open = async (theme = 'light') => {
  const context = await browser.newContext({ baseURL: server.base, storageState: admin, viewport: { width: 1440, height: 900 }, colorScheme: theme, reducedMotion: 'reduce', permissions: ['clipboard-read', 'clipboard-write'] });
  context.setDefaultTimeout(6000);
  return context.newPage();
};
// Names of records and numbers differ per row, one of each kind is enough
const kind = (name) => name.replace(/\d+/g, '#').replace(/^(Select|Edit|Delete|Run|History of|View|Copy) .+/, '$1 …');
const list = (page) => page.evaluate((selector) => [...document.querySelectorAll(selector)].map((el, index) => ({ index, tag: el.tagName, type: el.type, row: !!el.closest('tbody,li'), canvas: !!el.closest('.svelte-flow__node,.svelte-flow__edge,.svelte-flow__edge-label,.svelte-flow__edgelabel-renderer'), fixed: el.readOnly === true, shown: el.checkVisibility({ visibilityProperty: true }) && el.getClientRects().length > 0 && !el.closest('[inert],altcha-widget'), off: el.disabled, nav: !!el.closest('nav,.sidebar,aside:not(.sheet)'), name: (el.getAttribute('aria-label') || [...(el.labels ?? [])].map((l) => l.textContent).join(' ') || el.textContent || el.placeholder || '').trim().replace(/\s+/g, ' ').slice(0, 60) })), CONTROLS);

// The first page that shows a shell control checks it
const shellSeen = new Set();
const jobs = [];
for (const [route, path] of Object.entries(ROUTES)) {
  jobs.push(async () => {
    const page = await open();
    page.on('dialog', (d) => d.accept());
    const issues = watch(page, (t) => /\b(400|409)\b/.test(t));
    const load = async () => {
      await page.goto(path);
      await page.waitForSelector('.main', { timeout: 8000 });
      await settle(page);
    };
    await load();
    const all = await list(page);
    const seen = new Set();
    const chosen = all.filter((c) => {
      const key = `${c.tag} ${kind(c.name)}`;
      const shell = SHELL.includes(c.name);
      if (!c.shown || c.off || c.fixed || seen.has(key) || (shell && shellSeen.has(c.name)) || (path.startsWith('/admin') && c.tag === 'A' && path !== '/admin')) return false;
      seen.add(key);
      if (shell) shellSeen.add(c.name);
      return true;
    });
    used[route] = chosen.map((c) => `${c.tag.toLowerCase()} ${kind(c.name)}`);
    for (const c of chosen) {
      const before = issues.length;
      let failure = '';
      try {
        // Rows can arrive after loading, so the control is found again by name
        const all = (await list(page)).filter((x) => x.shown && !x.off && x.tag === c.tag);
        // Runs of other checks push rows off the first page, another row has the same control
        const now = all.find((x) => kind(x.name) === kind(c.name)) ?? (c.row ? all.find((x) => x.row) : undefined);
        if (!now) throw new Error('control is gone after a reload');
        const target = page.locator(CONTROLS).nth(now.index);
        if (now.canvas) {
          // Buttons on a step or line show under the pointer only
          const box = await target.boundingBox();
          const step = await target.evaluate((el) => {
            const r = el.closest('.svelte-flow__node')?.getBoundingClientRect();
            return r && { x: r.x + r.width / 2, y: r.y + r.height / 2 };
          });
          if (step) await page.mouse.move(step.x, step.y, { steps: 3 });
          await page.mouse.move(box.x + box.width / 2, box.y + box.height / 2, { steps: 4 });
          await page.waitForTimeout(200);
        }
        if (c.tag === 'SELECT') {
          const n = await target.locator('option:not([disabled])').count();
          await target.selectOption({ index: Math.min(1, n - 1) }, { timeout: 2500 });
        } else if (['INPUT', 'TEXTAREA'].includes(c.tag) && !['checkbox', 'radio', 'range'].includes(c.type)) {
          if (c.type === 'number') await target.fill('7', { timeout: 2500 });
          else if (c.type === 'time') await target.fill('03:00', { timeout: 2500 });
          else if (!['datetime-local', 'date', 'file'].includes(c.type)) await target.fill('sweep <b>é</b>', { timeout: 2500 });
        } else await target.click({ timeout: 2500 });
        await page.waitForTimeout(120);
        if ((await page.evaluate(() => document.body.innerText.trim().length)) < 10) failure = 'blank page';
      } catch (e) {
        failure = e.message.split('\n').slice(0, 6).join(' ');
      }
      // The page needs time to show the message that it logged
      if (issues.length > before) await page.waitForTimeout(800);
      check(`${route} controls`, `${c.tag.toLowerCase()} ${kind(c.name)}`, !failure && issues.length === before, `${failure} ${issues.slice(before).join('\n')}`);
      // Each control starts from the page as it opens, without the filters it saved
      await page.evaluate(() => Object.keys(localStorage).filter((k) => k !== 'reef_session').forEach((k) => localStorage.removeItem(k)));
      await load().catch(() => {});
    }
    await page.context().close();
  });
}

const headers = { Authorization: `Bearer ${server.token}`, 'Content-Type': 'application/json', Origin: server.base };
const { nodes } = await (await fetch(`${server.base}/api/workflows/catalog`, { headers })).json();
for (const type of nodes.map((n) => n.type)) {
  jobs.push(async () => {
    const theme = nodes.findIndex((n) => n.type === type) % 2 ? 'dark' : 'light';
    const page = await open(theme);
    const issues = watch(page, (t) => /\b400\b/.test(t));
    page.on('dialog', (d) => d.accept());
    const area = `step ${type}`;
    try {
      const document = { nodes: [{ id: 'step', type, x: 40, y: 80, config: {} }], edges: [], reef: 1 };
      const saved = await fetch(`${server.base}/api/workflows`, { method: 'POST', headers, body: JSON.stringify({ name: `Step ${type}`, active: false, nodes: document.nodes, edges: [] }) });
      if (saved.status !== 201) {
        // Steps with required settings are added through the step picker
        await page.goto('/workflows/new');
        await settle(page);
        await page.locator('.svelte-flow__pane').click({ position: { x: 600, y: 500 } });
        await page.keyboard.press('/');
        await page.locator('#workflow-steps input').first().fill(nodes.find((n) => n.type === type).label);
        await page.waitForTimeout(150);
        await page.keyboard.press('Enter');
        await page.waitForTimeout(400);
      } else {
        await page.goto(`/workflows/${(await saved.json()).id}`);
        await settle(page);
        await page.locator('.svelte-flow__node').first().click();
        await page.waitForTimeout(400);
      }
      const found = await page.evaluate(inspect);
      check(area, 'Settings open', (await page.locator('.svelte-flow__node').count()) > 0 && found.controls.length > 25, found.controls.length);
      check(area, 'Controls have a name', !found.unnamed.length, found.unnamed.join('\n'));
      check(area, 'Text contrast', !found.contrast.length, found.contrast.join(' | '));
      check(area, 'Ids are unique', !found.duplicates.length, found.duplicates.join());
      check(area, 'No broken values', !found.broken, found.broken);
      // Every select and switch of the step, because they show other fields
      const selects = page.locator('.inspector select, aside select');
      for (let i = 0; i < (await selects.count()); i++) {
        const n = await selects.nth(i).locator('option:not([disabled])').count();
        for (let o = 0; o < Math.min(n, 8); o++) await selects.nth(i).selectOption({ index: o }, { timeout: 1500 }).catch(() => {});
      }
      const after = await page.evaluate(inspect);
      check(area, 'Controls keep a name after each choice', !after.unnamed.length, after.unnamed.join('\n'));
      used[area] = after.controls.slice(0, 80);
    } catch (e) {
      check(area, 'Completes', false, e.message);
    }
    check(area, 'No errors', !issues.length, issues.join('\n'));
    await page.context().close();
  });
}
await pool(jobs, 10);
await browser.close();
const failed = results.filter((r) => !r.pass);
writeFileSync(join(process.env.WORK_DIR, 'sweep-report.json'), JSON.stringify({ total: results.length, failed: failed.length, used, results }, null, 1));
console.log(`${results.length - failed.length} of ${results.length} passed in ${((Date.now() - started) / 1000).toFixed(0)} s`);
process.exit(failed.length ? 1 : 0);
