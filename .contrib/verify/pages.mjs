#!/usr/bin/env node
// Opens every route in every theme and size, for each role, and with a slow, failing or absent API
import { writeFileSync, mkdirSync } from 'node:fs';
import { join } from 'node:path';
import { check, chromium, pool, results, server, settle, signIn, watch } from './browser.mjs';
import { inspect } from './inspect.mjs';
import { ADMIN_TABS, REDIRECTS, ROUTES } from './routes.mjs';

const started = Date.now();
const shots = join(process.env.WORK_DIR, 'shots');
mkdirSync(shots, { recursive: true });
const browser = await chromium.launch();
const [admin, user] = await Promise.all([signIn(browser, 'admin@reef.local'), signIn(browser, 'user@reef.local')]);
const open = async (state, size = [1440, 900], theme = 'light') => {
  const context = await browser.newContext({ baseURL: server.base, storageState: state, viewport: { width: size[0], height: size[1] }, colorScheme: theme, reducedMotion: 'reduce' });
  return context.newPage();
};

const inventory = {};
const links = new Set();
const jobs = [];
const VIEWS = [[1440, 900, 'light'], [1440, 900, 'dark'], [1024, 768, 'light'], [1024, 768, 'dark'], [768, 1024, 'light'], [768, 1024, 'dark']];
for (const [route, path] of Object.entries(ROUTES))
  for (const [w, h, theme] of VIEWS)
    jobs.push(async () => {
      const page = await open(admin, [w, h], theme);
      const issues = watch(page);
      const area = `${route} ${w} ${theme}`;
      try {
        await page.goto(path);
        await page.waitForSelector('.main, form', { timeout: 8000 });
        await settle(page);
        const a = await page.evaluate(inspect);
        await page.screenshot({ path: join(shots, `${route.replace(/[^a-z0-9]+/gi, '_')}-${w}-${theme}.png`) });
        check(area, 'Controls have a name', !a.unnamed.length, a.unnamed.join('\n'));
        check(area, 'No horizontal scroll', a.overflow <= 0, a.overflow);
        check(area, 'One main heading', a.headings.length === 1, JSON.stringify(a.headings));
        check(area, 'Text contrast', !a.contrast.length, a.contrast.join(' | '));
        check(area, 'Ids are unique', !a.duplicates.length, a.duplicates.join());
        check(area, 'Controls are 24 px or larger', !a.small.length, a.small.join(' | '));
        check(area, 'No broken values', !a.broken, a.broken);
        a.links.forEach((l) => links.add(l));
        if (w === 1440 && theme === 'light') {
          let asked = 0;
          const count = (r) => (asked += r.url().includes('/api/'));
          page.on('request', count);
          await page.waitForTimeout(800);
          page.off('request', count);
          check(area, 'An idle page sends few requests', asked <= 8, `${asked} in 800 ms`);
          inventory[route] = a.controls;
          const url = page.url();
          await page.reload();
          await page.waitForSelector('.main, form', { timeout: 8000 });
          await settle(page);
          const b = await page.evaluate(inspect);
          check(area, 'Reload shows the same page', page.url() === url && Math.abs(b.controls.length - a.controls.length) <= 1, `${url} ${page.url()} ${a.controls.length} ${b.controls.length}`);
        }
      } catch (e) {
        check(area, 'Opens', false, e.message);
      }
      check(area, 'No console, page or network errors', !issues.length, issues.join('\n'));
      await page.context().close();
    });

const admins = [...ADMIN_TABS.map((t) => `/admin/${t}`), '/admin'];
for (const [route, path] of Object.entries(ROUTES)) {
  jobs.push(async () => {
    const page = await open(user);
    const issues = watch(page);
    await page.goto(path);
    await settle(page);
    const text = await page.locator('.main').innerText().catch(() => '');
    if (admins.includes(path)) check(`${route} as User`, 'Admin page stays closed', /No page exists/.test(text), text.slice(0, 300));
    else check(`${route} as User`, 'Opens', text.length > 10, `${page.url()} ${text}`);
    check(`${route} as User`, 'No errors', !issues.length, issues.join('\n'));
    await page.context().close();
  });
  jobs.push(async () => {
    const page = await open(undefined);
    await page.goto(`${path}?probe=a%20b`);
    await page.waitForSelector('#username', { timeout: 6000 }).catch(() => {});
    const next = new URL(page.url()).searchParams.get('next');
    check(`${route} signed out`, 'Goes to login and keeps the address', page.url().includes('/login') && next === `${path}?probe=a%20b`, page.url());
    await page.context().close();
  });
}
for (const [from, to] of Object.entries(REDIRECTS))
  jobs.push(async () => {
    const page = await open(admin);
    const issues = watch(page);
    await page.goto(from);
    await settle(page);
    check('Old address', `${from} opens ${to}`, page.url() === server.base + to && !issues.length, `${page.url()} ${issues.join()}`);
    await page.context().close();
  });

const EMPTY = /\bNo (workflows|connections|secrets|destinations|templates|jobs|executions|runs|users|API keys|interpreters|clients|log entries|audit entries)\b/;
// The danger zone loads nothing until a button is used
const LISTS = Object.entries(ROUTES).filter(([r]) => !r.includes('new') && !r.includes('nope') && !r.includes('danger'));
for (const [route, path] of LISTS) {
  jobs.push(async () => {
    const page = await open(admin);
    const issues = watch(page, (t) => t.includes('500'));
    await page.route(/\/api\/(?!auth\/refresh)/, (r) => r.fulfill({ status: 500, contentType: 'application/json', body: '{"error":"Verify failure"}' }));
    await page.goto(path);
    await settle(page);
    const text = await page.evaluate(() => document.body.innerText);
    check(`${route} API 500`, 'Shows the error', /Verify failure/.test(text), text.slice(0, 400));
    check(`${route} API 500`, 'No false empty state', !EMPTY.test(text), text.slice(0, 900));
    check(`${route} API 500`, 'No uncaught errors', !issues.length, issues.join('\n'));
    await page.context().close();
  });
  jobs.push(async () => {
    const page = await open(admin);
    const issues = watch(page, (t) => /ERR_FAILED|ERR_INTERNET/.test(t));
    await page.route(/\/api\/(?!auth\/refresh)|\/health/, (r) => r.abort('failed'));
    await page.goto(path);
    await page.waitForTimeout(600);
    const text = await page.evaluate(() => document.body.innerText);
    check(`${route} offline`, 'Shows that Reef is unreachable', /Unable to reach backend/.test(text), text.slice(0, 300));
    check(`${route} offline`, 'No false empty state', !EMPTY.test(text), text.slice(0, 900));
    await page.unrouteAll();
    await page.getByRole('button', { name: 'Retry?' }).click();
    await page.waitForTimeout(700);
    check(`${route} offline`, 'Recovers without a reload', !/Unable to reach|Could not load/.test(await page.evaluate(() => document.body.innerText)));
    check(`${route} offline`, 'No uncaught errors', !issues.length, issues.join('\n'));
    await page.context().close();
  });
  jobs.push(async () => {
    const page = await open(admin);
    const issues = watch(page);
    await page.route(/\/api\/(?!auth\/refresh)/, async (r) => {
      await new Promise((s) => setTimeout(s, 1200));
      await r.continue().catch(() => {});
    });
    await page.goto(path);
    await page.waitForSelector('.main', { timeout: 8000 }).catch(() => {});
    await page.waitForTimeout(300);
    const text = await page.locator('.main').innerText().catch(() => '');
    check(`${route} slow`, 'No false empty state while loading', !EMPTY.test(text), text.slice(0, 300));
    await settle(page);
    check(`${route} slow`, 'No errors', !issues.length, issues.join('\n'));
    await page.context().close();
  });
}

await pool(jobs, 10);
await browser.close();
const known = new Set(Object.values(ROUTES).map((p) => p.split('?')[0]));
const unknown = [...links].filter((l) => l.startsWith('/') && !known.has(l.split(/[?#]/)[0]) && !/^\/(workflows|executions|connections|jobs|templates|destinations|secrets)\/[0-9A-Z]{26}/.test(l));
const failed = results.filter((r) => !r.pass);
writeFileSync(join(process.env.WORK_DIR, 'pages-report.json'), JSON.stringify({ total: results.length, failed: failed.length, unknown, inventory, results }, null, 1));
console.log(`links outside the route list: ${unknown.join(' ') || 'none'}`);
console.log(`${results.length - failed.length} of ${results.length} passed in ${((Date.now() - started) / 1000).toFixed(0)} s`);
process.exit(failed.length ? 1 : 0);
