import { createRequire } from 'node:module';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';

const require = createRequire(join(process.env.PLAYWRIGHT_DIR ?? process.cwd(), 'x.js'));
export const { chromium } = require('playwright');
export const server = JSON.parse(readFileSync(join(process.env.WORK_DIR, 'ui-server.json')));
export const results = [];

export function check(area, name, pass, detail = '') {
  results.push({ area, name, pass: !!pass, detail: pass ? '' : String(detail).slice(0, 3000) });
  if (!pass) console.log(`FAIL [${area}] ${name}: ${String(detail).slice(0, 260)}`);
}

// Signs in through the login page and returns the cookies for other contexts
export async function signIn(browser, username) {
  const context = await browser.newContext({ baseURL: server.base });
  const page = await context.newPage();
  await page.goto('/login');
  await page.fill('#username', username);
  await page.fill('#password', server.password);
  await page.waitForFunction(() => document.querySelector('altcha-widget [name=altcha], input[name=altcha]')?.value, null, { timeout: 15000 }).catch(() => {});
  await page.keyboard.press('Enter');
  await page.waitForURL('**/workflows', { timeout: 15000 });
  const state = await context.storageState();
  await context.close();
  return state;
}

// Records what must stay empty on every page: console errors, page errors and failed requests
export function watch(page, allow = () => false) {
  // The system page asks GitHub for the latest release, tests stay on this computer
  void page.route('https://api.github.com/**', (r) => r.fulfill({ json: { tag_name: 'v0.0.1', html_url: 'https://example.com' } }));
  const issues = [];
  const add = (text) => !allow(text) && issues.push(text);
  page.on('console', (m) => ['error', 'warning'].includes(m.type()) && add(`console ${m.type()}: ${m.text()} ${m.location().url}`));
  page.on('pageerror', (e) => add(`pageerror: ${e.message}`));
  page.on('requestfailed', (r) => r.failure()?.errorText !== 'net::ERR_ABORTED' && add(`request: ${r.method()} ${r.url()} ${r.failure()?.errorText}`));
  page.on('response', (r) => r.status() >= 400 && add(`response: ${r.status()} ${r.request().method()} ${r.url()}`));
  return issues;
}

export async function settle(page) {
  await page.waitForLoadState('networkidle', { timeout: 5000 }).catch(() => {});
  await page.waitForTimeout(150);
}

// Runs jobs with a fixed number of pages open
export async function pool(jobs, size = 8) {
  const queue = [...jobs];
  await Promise.all(Array.from({ length: size }, async () => {
    for (let job; (job = queue.shift()); ) await job();
  }));
}
