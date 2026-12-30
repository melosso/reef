#!/usr/bin/env node
// Creates, edits and deletes every kind of record in the browser with normal, hostile and repeated input
import { writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { check, chromium, pool, results, server, settle, signIn, watch } from './browser.mjs';

const started = Date.now();
const browser = await chromium.launch();
const admin = await signIn(browser, 'admin@reef.local');
const NASTY = `Zoë <img src=x onerror="window.pwned=1"> '; DROP TABLE Users;-- {{ 7*7 }} 漢字 🐟 مرحبا`;
const sqlite = 'Data Source=/tmp/reef-verify-none.db';

const FORMS = {
  connections: { path: '/connections', api: '/api/connections', name: '#c-name', fill: async (p) => { await p.selectOption('#c-type', 'Sqlite'); await p.fill('#c-string', sqlite); } },
  secrets: { path: '/secrets', api: '/api/secrets', name: '#s-name', fill: async (p) => { await p.fill('#s-value', 'value-1'); await p.fill('#s-host', 'api.example.com'); } },
  destinations: { path: '/destinations', api: '/api/destinations', name: '#d-name', fill: async () => {} },
  templates: { path: '/templates', api: '/api/templates', name: '#t-name', fill: async (p) => { await p.selectOption('#t-type', 'ScribanTemplate'); await p.click('#t-content'); await p.keyboard.type('<p>{{ rows.size }}</p>', { delay: 0 }); } },
  jobs: { path: '/jobs', api: '/api/jobs', name: '#j-name', guard: true, fill: async (p) => { await p.selectOption('#j-sched', '2'); await p.fill('#j-int', '600'); } },
};
const open = async () => (await browser.newContext({ baseURL: server.base, storageState: admin, viewport: { width: 1440, height: 900 }, reducedMotion: 'reduce' })).newPage();
const saveButton = (p) => p.locator('.sheet .btn.primary[type=submit]');
const count = async (p) => p.locator('table.data tbody tr.clickable').count();
const pwned = (p) => p.evaluate(() => window.pwned);

const jobs = [];
for (const [kind, f] of Object.entries(FORMS)) {
  const run = (name, body, allow) =>
    jobs.push(async () => {
      const page = await open();
      const issues = watch(page, allow);
      const area = `${kind}: ${name}`;
      try {
        await page.goto(`${f.path}/new`);
        await page.waitForSelector(f.name, { timeout: 8000 });
        await settle(page);
        await body(page, (label, pass, detail) => check(area, label, pass, detail));
      } catch (e) {
        check(area, 'Completes', false, e.message);
      }
      check(area, 'No unexpected errors', !issues.length, issues.join('\n'));
      check(area, 'No script from input runs', !(await pwned(page).catch(() => 0)));
      await page.context().close();
    });

  run('empty form', async (p, ok) => {
    await saveButton(p).click();
    await p.waitForSelector('[data-sonner-toast][data-type=error]', { timeout: 4000 }).catch(() => {});
    const toast = await p.locator('[data-sonner-toast]').allInnerTexts();
    ok('Backend explains what is missing', toast.some((t) => t.length > 5 && !/status \d|exception|object reference/i.test(t)), toast.join('|'));
    ok('Form stays open', await p.locator(f.name).isVisible());
    ok('Name is marked', (await p.getAttribute(f.name, 'aria-invalid')) === 'true');
  }, (t) => /\b400\b/.test(t));

  run('hostile text, saved twice, then edited and deleted', async (p, ok) => {
    const name = `${NASTY} ${kind}`;
    let posts = 0;
    let release;
    const held = new Promise((done) => (release = done));
    p.on('request', (r) => r.method() === 'POST' && new URL(r.url()).pathname === f.api && posts++);
    await p.route(`**${f.api}`, async (r) => {
      if (r.request().method() === 'POST') await held;
      await r.continue();
    });
    await f.fill(p);
    await p.fill(f.name, name);
    await saveButton(p).click();
    await p.waitForTimeout(80);
    ok('Save shows that it is busy', (await saveButton(p).getAttribute('aria-busy')) === 'true');
    await saveButton(p).click({ timeout: 1000 }).catch(() => {});
    await p.focus(f.name);
    await p.keyboard.press('Enter');
    release();
    await p.waitForSelector('.sheet', { state: 'detached', timeout: 6000 });
    await settle(p);
    ok('Repeated save sends one request', posts === 1, posts);
    const row = p.locator('tbody tr', { hasText: `漢字 🐟 مرحبا ${kind}` });
    ok('Row shows the exact text once', (await row.count()) === 1 && (await row.innerText()).includes(name), `${await row.count()}`);
    await p.reload();
    await settle(p);
    ok('Row is there after a reload', (await row.count()) === 1);
    await row.locator('td').nth(1).click();
    await p.waitForSelector(f.name);
    await p.keyboard.press('Escape');
    ok('Unchanged record closes without a question', await p.waitForSelector('.sheet', { state: 'detached', timeout: 1500 }).then(() => true, () => false));
    await row.locator('td').nth(1).click();
    await p.waitForSelector(f.name);
    ok('Edit shows the saved name', (await p.inputValue(f.name)) === name, await p.inputValue(f.name));
    const deep = p.url();
    await p.reload();
    await p.waitForSelector(f.name, { timeout: 5000 });
    ok('Address of the record opens it again', p.url() === deep && (await p.inputValue(f.name)) === name);
    await p.fill(f.name, `Renamed ${kind}`);
    await p.waitForTimeout(50);
    await saveButton(p).click();
    await p.waitForSelector('.sheet', { state: 'detached', timeout: 6000 });
    await settle(p);
    const renamed = p.locator('tbody tr', { hasText: `Renamed ${kind}` });
    ok('Renamed row is listed', (await renamed.count()) === 1);
    const before = await count(p);
    await renamed.getByRole('button', { name: /^Delete/ }).click();
    await p.waitForSelector('dialog[open]');
    await p.keyboard.press('Escape');
    ok('Escape cancels the delete', (await count(p)) === before && !(await p.locator('dialog[open]').count()));
    await renamed.getByRole('button', { name: /^Delete/ }).click();
    await p.locator('dialog[open] button[type=submit]').dblclick();
    await settle(p);
    ok('Confirm deletes the row', await renamed.waitFor({ state: 'detached', timeout: 4000 }).then(() => true, () => false));
    await p.goto(deep);
    await settle(p);
    ok('Deleted record address explains itself', /not found/i.test(await p.evaluate(() => document.body.innerText)));
  }, (t) => /\b404\b/.test(t));

  run('very long name', async (p, ok) => {
    await f.fill(p);
    await p.fill(f.name, 'W'.repeat(5000));
    await saveButton(p).click();
    await p.waitForTimeout(900);
    const saved = !(await p.locator('.sheet').count());
    const overflow = await p.evaluate(() => document.documentElement.scrollWidth - innerWidth);
    const toast = (await p.locator('[data-sonner-toast]').allInnerTexts()).join('|');
    ok('Is refused with a reason', !saved && /characters|long/i.test(toast), `saved ${saved}: ${toast.slice(0, 200)}`);
    ok('Layout holds', overflow <= 0, overflow);
  }, (t) => /\b400\b/.test(t));

  run('server error, then retry', async (p, ok) => {
    let fail = true;
    await p.route(`**${f.api}`, (r) => (r.request().method() === 'POST' && fail ? r.fulfill({ status: 500, contentType: 'application/json', body: '{"error":"Verify failure"}' }) : r.continue()));
    await f.fill(p);
    await p.fill(f.name, `Retry ${kind}`);
    await saveButton(p).click();
    await p.waitForSelector('[data-sonner-toast][data-type=error]');
    ok('Input survives the error', (await p.inputValue(f.name)) === `Retry ${kind}`);
    ok('Save is ready again', (await saveButton(p).getAttribute('aria-busy')) !== 'true');
    fail = false;
    await saveButton(p).click();
    await p.waitForSelector('.sheet', { state: 'detached', timeout: 6000 });
    await settle(p);
    const row = p.locator('tbody tr', { hasText: `Retry ${kind}` });
    ok('Second attempt saves', (await row.count()) === 1);
    ok('Old error is gone', !(await p.locator('[data-sonner-toast][data-type=error]', { hasText: 'Verify failure' }).count()));
    // Same name again
    await p.goto(`${f.path}/new`);
    await p.waitForSelector(f.name);
    await f.fill(p);
    await p.fill(f.name, `Retry ${kind}`);
    await saveButton(p).click();
    await p.waitForTimeout(900);
    const refused = (await p.locator('.sheet').count()) > 0;
    const toast = (await p.locator('[data-sonner-toast]').allInnerTexts()).join('|');
    ok('Duplicate name is refused in words or allowed', !refused || (/exist|already|in use|unique name/i.test(toast) && !/constraint|SQLite/i.test(toast)), toast);
    await p.goto(f.path);
    await settle(p);
    for (let left = await row.count(); left; left--) {
      await row.first().getByRole('button', { name: /^Delete/ }).click();
      await p.locator('dialog[open] button[type=submit]').click();
      await row.nth(left - 1).waitFor({ state: 'detached' });
    }
  }, (t) => /\b(500|400|409)\b/.test(t));

  run('keyboard, history and cancel', async (p, ok) => {
    await p.goto(f.path);
    await settle(p);
    await p.locator('.main').getByRole('button', { name: /^New / }).first().focus();
    await p.keyboard.press('Enter');
    await p.waitForSelector(f.name);
    await p.waitForTimeout(100);
    ok('Focus moves into the panel', await p.evaluate(() => !!document.activeElement.closest('.sheet')), await p.evaluate(() => document.activeElement.outerHTML.slice(0, 120)));
    let inside = true;
    for (let i = 0; i < 40; i++) {
      await p.keyboard.press('Tab');
      inside &&= await p.evaluate(() => document.activeElement === document.body || !!document.activeElement.closest('.sheet,[data-sonner-toaster],.bar'));
    }
    ok('Tab stays in the panel', inside);
    await p.keyboard.press('Escape');
    await p.waitForSelector('.sheet', { state: 'detached', timeout: 2000 });
    ok('Escape closes the panel', new URL(p.url()).pathname === f.path);
    ok('Focus returns to the button that opened it', await p.evaluate(() => /^New /.test(document.activeElement.innerText ?? '')), await p.evaluate(() => document.activeElement.outerHTML.slice(0, 120)));
    await p.goBack();
    ok('Back opens the panel again', await p.waitForSelector(f.name, { timeout: 2000 }).then(() => true, () => false));
    await p.goForward();
    ok('Forward closes it', await p.waitForSelector('.sheet', { state: 'detached', timeout: 2000 }).then(() => true, () => false));
    const total = await count(p);
    await p.getByRole('searchbox').first().fill('zzz-no-match');
    ok('Search without a match says so', /No \w+ match/i.test(await p.locator('tbody').innerText()), await p.locator('tbody').innerText());
    await p.getByRole('searchbox').first().fill('');
    ok('Clearing the search restores the list', (await count(p)) === total);
    await p.locator('th button').first().click();
    const sorted = await p.locator('th[aria-sort=ascending],th[aria-sort=descending]').count();
    await p.reload();
    await settle(p);
    ok('Sorting works and survives a reload', sorted === 1 && (await p.locator('th[aria-sort=ascending],th[aria-sort=descending]').count()) === 1, sorted);
  });

  run('unsaved input', async (p, ok) => {
    await p.fill(f.name, 'Half typed');
    await p.keyboard.press('Escape');
    await p.waitForTimeout(200);
    ok('Escape asks before it drops typed input', (await p.locator('dialog[open]').count()) === 1);
    if (!(await p.locator('dialog[open]').count())) return;
    await p.getByRole('button', { name: 'Cancel' }).last().click();
    ok('Cancel keeps the input', (await p.inputValue(f.name)) === 'Half typed');
    await p.goBack().catch(() => {});
  });

  run('session ends', async (p, ok) => {
    await f.fill(p);
    await p.fill(f.name, 'Late');
    await settle(p);
    await p.context().clearCookies();
    await p.route('**/api/**', (r) => (r.request().url().includes('/api/auth/') ? r.continue() : r.fulfill({ status: 401, contentType: 'application/json', body: '{"error":"Sign in again"}' })));
    await saveButton(p).click();
    await p.waitForURL('**/login?next=*', { timeout: 5000 }).catch(() => {});
    ok('Goes to login and comes back here', new URL(p.url()).searchParams.get('next') === `${f.path}/new`, p.url());
  }, (t) => /\b401\b|Sign in again/.test(t));
}

await pool(jobs, 8);
await browser.close();
const failed = results.filter((r) => !r.pass);
writeFileSync(join(process.env.WORK_DIR, 'forms-report.json'), JSON.stringify({ total: results.length, failed: failed.length, results }, null, 1));
console.log(`${results.length - failed.length} of ${results.length} passed in ${((Date.now() - started) / 1000).toFixed(0)} s`);
process.exit(failed.length ? 1 : 0);
