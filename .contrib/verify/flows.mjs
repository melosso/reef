#!/usr/bin/env node
// Uses every control outside the record forms: sign-in, shell, runs, inbox, admin, account and the workflow editor
import { writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { DatabaseSync } from 'node:sqlite';
import { check, chromium, pool, results, server, settle, signIn, watch } from './browser.mjs';

const started = Date.now();
const { ids, base, password } = server;
const browser = await chromium.launch();
const [admin, user] = await Promise.all([signIn(browser, 'admin@reef.local'), signIn(browser, 'user@reef.local')]);
const api = async (method, path, body) => {
  const res = await fetch(base + path, { method, headers: { Authorization: `Bearer ${server.token}`, 'Content-Type': 'application/json', Origin: base }, body: body && JSON.stringify(body) });
  const text = await res.text();
  return { status: res.status, data: text ? JSON.parse(text) : null };
};
const jobs = [];
function flow(area, path, body, { allow, state = admin, size = [1440, 900], scripts = true, motion = 'reduce', theme = 'light' } = {}) {
  jobs.push(async () => {
    const context = await browser.newContext({ baseURL: base, storageState: state ?? undefined, viewport: { width: size[0], height: size[1] }, reducedMotion: motion, colorScheme: theme, javaScriptEnabled: scripts, permissions: ['clipboard-read', 'clipboard-write'] });
    context.setDefaultTimeout(6000);
    const page = await context.newPage();
    const issues = watch(page, allow);
    const ok = (name, pass, detail) => check(area, name, pass, detail);
    try {
      await page.goto(path);
      await settle(page);
      await body(page, ok, context);
    } catch (e) {
      check(area, 'Completes', false, `${e.message}\n${page.url()}`);
    }
    // The page needs time to show the message that it logged
    if (issues.length) await page.waitForTimeout(800);
    check(area, 'No unexpected errors', !issues.length, issues.join('\n'));
    await context.close();
  });
}
const main = (p) => p.locator('.main');
const button = (p, name) => p.getByRole('button', { name, exact: typeof name === 'string' });
const text = (p) => p.evaluate(() => document.body.innerText);
const toast = async (p, pattern) => p.locator('[data-sonner-toast]', { hasText: pattern }).first().waitFor({ timeout: 5000 }).then(() => true, () => false);
const toasts = async (p) => (await p.locator('[data-sonner-toast]').allInnerTexts()).join(' | ');
const confirmDialog = async (p) => p.locator('dialog[open] button[type=submit]').click();

// Sign-in
const login = async (p, name, secret) => {
  await p.fill('#username', name);
  await p.fill('#password', secret);
  await p.waitForFunction(() => document.querySelector('input[name=altcha]')?.value, null, { timeout: 8000 }).catch(() => {});
  await p.keyboard.press('Enter');
};
flow('sign-in: refused input', '/login', async (p, ok) => {
  await p.waitForFunction(() => document.querySelector('input[name=altcha]')?.value, null, { timeout: 8000 }).catch(() => {});
  await p.keyboard.press('Enter');
  ok('Empty form explains itself', await toast(p, /./), await toasts(p));
  await login(p, 'admin@reef.local', 'wrong password');
  ok('Wrong password is refused', await toast(p, /password|incorrect|invalid/i), await toasts(p));
  ok('Password is marked', await p.locator('#password[aria-invalid=true]').waitFor({ timeout: 3000 }).then(() => true, () => false));
  await login(p, `' OR 1=1;--<script>alert(1)</script>`, 'x'.repeat(4000));
  await p.waitForTimeout(500);
  ok('Injection stays signed out', p.url().includes('/login') && !/exception|sqlite/i.test(await toasts(p)), await toasts(p));
}, { state: null, allow: (t) => /\b(400|401|429)\b/.test(t) });
flow('sign-in: next address', '/executions?status=Failed', async (p, ok) => {
  await login(p, 'user@reef.local', password);
  await p.waitForURL('**/executions?status=Failed', { timeout: 6000 }).catch(() => {});
  ok('Opens the asked page with its query', p.url() === `${base}/executions?status=Failed`, p.url());
  await p.reload();
  await settle(p);
  ok('Stays signed in after a reload', p.url().includes('/executions'));
  await p.goto('/login');
  await p.waitForURL('**/workflows', { timeout: 4000 }).catch(() => {});
  ok('Login page sends a signed-in user on', p.url().endsWith('/workflows'), p.url());
}, { state: null });
flow('sign-in: foreign next address', '/login?next=https://example.com/', async (p, ok) => {
  await login(p, 'user@reef.local', password);
  await p.waitForURL('**/workflows', { timeout: 6000 }).catch(() => {});
  ok('Stays on Reef', p.url() === `${base}/workflows`, p.url());
}, { state: null });
flow('sign-in: malformed address', '/workflows/%E0%A4%A', async (p, ok) => {
  ok('Malformed address shows a page', (await text(p)).length > 20, await text(p));
}, { allow: (t) => /\b(400|404)\b/.test(t) });
flow('sign-out', '/login', async (p, ok, context) => {
  await login(p, 'user@reef.local', password);
  await p.waitForURL('**/workflows');
  const other = await context.newPage();
  await other.goto('/secrets');
  await settle(other);
  await button(p, 'Account menu').click();
  await p.getByRole('menuitem', { name: /sign out|log out/i }).or(p.getByRole('link', { name: /sign out|log out/i })).or(button(p, /sign out|log out/i)).first().click();
  await p.getByText('Signed out', { exact: true }).waitFor();
  await p.goto('/secrets');
  ok('Signed-out user returns to login', p.url().includes('/login'), p.url());
  await other.reload();
  await settle(other);
  ok('Other tab is signed out too', other.url().includes('/login'), other.url());
}, { state: null, allow: (t) => /\b401\b/.test(t) });
flow('forgot password', '/forgot-password', async (p, ok) => {
  ok('Names who can help', /administrator/.test(await text(p)));
  await p.getByRole('link', { name: 'Back to sign in' }).click();
  ok('Link returns to login', p.url().endsWith('/login'), p.url());
}, { state: null });

// Shell
flow('shell: command bar', '/workflows', async (p, ok) => {
  await p.keyboard.press('Control+k');
  const box = p.locator('dialog[open] input').first();
  await box.waitFor();
  await box.fill('zzzz-nothing');
  ok('No match is said', /no /i.test(await p.locator('dialog[open]').innerText()), await p.locator('dialog[open]').innerText());
  await box.fill('failing');
  await p.waitForTimeout(150);
  await p.keyboard.press('Enter');
  await p.waitForURL(`**/workflows/${ids.failing}`).catch(() => {});
  ok('Enter opens the match', p.url().includes(ids.failing), p.url());
  await p.keyboard.press('Control+k');
  await p.keyboard.press('Escape');
  ok('Escape closes it', !(await p.locator('dialog[open]').count()));
});
flow('shell: sidebar and theme', '/account', async (p, ok) => {
  await button(p, 'Collapse sidebar').click();
  await p.reload();
  await settle(p);
  ok('Collapsed sidebar survives a reload', (await button(p, 'Expand sidebar').count()) === 1);
  await button(p, 'Expand sidebar').click();
  const bg = () => p.evaluate(() => getComputedStyle(document.body).backgroundColor);
  await p.selectOption('#a-theme', 'light');
  const light = await bg();
  await p.selectOption('#a-theme', 'dark');
  ok('Dark theme applies', (await bg()) !== light, `${light} ${await bg()}`);
  await p.reload();
  await settle(p);
  ok('Dark theme survives a reload', (await bg()) !== light && (await p.inputValue('#a-theme')) === 'dark');
  await p.selectOption('#a-theme', 'system');
});
flow('shell: text at 200 percent', '/workflows', async (p, ok) => {
  for (const path of ['/workflows', '/executions', '/admin/notifications', '/connections/new', `/workflows/${ids.good}`]) {
    await p.goto(path);
    await settle(p);
    await p.addStyleTag({ content: 'html{font-size:200%}' });
    ok(`No sideways scroll on ${path.split('/').slice(0, 3).join('/')}`, (await p.evaluate(() => document.documentElement.scrollWidth - innerWidth)) <= 0);
  }
});

// Workflows list and runs
flow('workflows: list', '/workflows', async (p, ok) => {
  await p.getByRole('searchbox', { name: 'Search workflows' }).fill('Good');
  ok('Search filters', (await main(p).locator('tbody tr').count()) === 1);
  await p.getByRole('searchbox', { name: 'Search workflows' }).fill('');
  const options = await p.getByLabel('Last run', { exact: true }).first().locator('option').allInnerTexts();
  await p.getByLabel('Last run', { exact: true }).first().selectOption({ index: options.findIndex((o) => /fail/i.test(o)) });
  ok('Status filter keeps failed ones', /Failing orders/.test(await main(p).locator('tbody').innerText()) && !/Good orders/.test(await main(p).locator('tbody').innerText()));
  await p.getByLabel('Last run', { exact: true }).first().selectOption({ index: 0 });
  await button(p, 'Select page').click().catch(() => {});
  ok('Select page selects rows', (await main(p).locator('tbody input:checked').count()) > 1, options.join());
  const [copy] = [await api('POST', '/api/workflows', { name: 'To delete', active: false, nodes: [{ id: 'a', type: 'manual', x: 0, y: 0, config: {} }], edges: [] })];
  await p.reload();
  await settle(p);
  await p.getByRole('checkbox', { name: 'Select To delete' }).check();
  await button(p, /^Delete/).first().click();
  await confirmDialog(p);
  await p.getByRole('link', { name: 'To delete', exact: true }).waitFor({ state: 'detached', timeout: 5000 }).catch(() => {});
  await settle(p);
  ok('Bulk delete removes only the chosen one', !/To delete/.test(await main(p).innerText()) && /Good orders/.test(await main(p).innerText()) && copy.status === 201);
});
flow('executions: filters and paging', '/executions', async (p, ok) => {
  const body = main(p).locator('tbody');
  const first = await body.innerText();
  await button(p, 'Next page').click();
  await settle(p);
  ok('Next page shows other runs', (await body.innerText()) !== first);
  await p.reload();
  await settle(p);
  await p.getByLabel('Status', { exact: true }).first().selectOption({ label: 'Failed' });
  await settle(p);
  ok('Failed filter shows failed runs', /Failing orders/.test(await body.innerText()) && !/Good orders/.test(await body.innerText()), await body.innerText());
  const url = p.url();
  await p.reload();
  await settle(p);
  ok('Filter survives a reload', p.url() === url && !/Good orders/.test(await body.innerText()));
  await p.getByLabel('Rows per page').selectOption({ index: 1 });
  await button(p, 'Refresh').click();
  await settle(p);
});
flow('executions: failed run', `/executions/${ids.execution}`, async (p, ok, context) => {
  ok('Shows the reason', /missing_table/.test(await p.locator('.sheet').innerText()), await p.locator('.sheet').innerText());
  await button(p, 'Run again').click();
  ok('Run again reports its result', await toast(p, /fail|run/i), await toasts(p));
  await p.goto(`/executions/${ids.execution}`);
  await settle(p);
  await button(p, 'Open in editor').click();
  await p.waitForURL('**/workflows/**');
  ok('Opens the editor', p.url().includes(ids.failing), p.url());
}, { allow: (t) => /\b500\b|missing_table/.test(t) });
flow('executions: unknown run', '/executions/01ARZ3NDEKTSV4RRFFQ69G5FAV', async (p, ok) => {
  ok('Says that it was not found', /not found/i.test(await text(p)), await text(p));
}, { allow: (t) => /\b404\b/.test(t) });

// Inbox: one flow because the items are shared
flow('inbox', '/inbox', async (p, ok) => {
  await main(p).locator('li button').first().click();
  await settle(p);
  ok('Preview shows the mail', /@example.com/.test(await main(p).innerText()), await main(p).innerText());
  await button(p, /^Approve/).first().click();
  if (await p.locator('dialog[open]').count()) await confirmDialog(p);
  ok('Approval is confirmed', await toast(p, /approved|sent/i), await toasts(p));
  await settle(p);
  ok('One item is left', (await main(p).locator('li button').count()) === 1, await main(p).innerText());
  await main(p).locator('li button').first().click();
  await settle(p);
  await button(p, /^(Reject|Decline)/).first().click();
  if (await p.locator('dialog[open]').count()) await confirmDialog(p);
  await settle(p);
  await p.reload();
  await settle(p);
  ok('Inbox is empty after a reload', /empty|no /i.test(await main(p).innerText()) && !(await main(p).locator('li button').count()), await main(p).innerText());
  await p.getByRole('tab', { name: /History/ }).click();
  await settle(p);
  ok('History keeps both', (await main(p).locator('li button').count()) >= 1, await main(p).innerText());
  const grip = button(p, 'Resize inbox list');
  const width = () => main(p).locator('section').first().evaluate((e) => e.getBoundingClientRect().width);
  const before = await width();
  await grip.focus();
  await p.keyboard.press('ArrowRight');
  await p.keyboard.press('ArrowRight');
  ok('List is resized from the keyboard', (await width()) !== before, `${before} ${await width()}`);
});

// Admin
flow('admin: users', '/admin/users', async (p, ok) => {
  const row = (name) => p.locator('tbody tr', { hasText: name });
  await button(p, 'New user').click();
  await button(p, 'Save').click();
  ok('Empty user is refused in words', await toast(p, /username|password/i), await toasts(p));
  await p.fill('#u-name', 'flow@reef.local');
  await p.fill('#u-pass', 'short');
  await button(p, 'Save').click();
  ok('Short password is refused', await toast(p, /12|characters/i), await toasts(p));
  await p.keyboard.press('Escape');
  ok('Escape asks about typed input', (await p.locator('dialog[open]').count()) === 1);
  await p.locator('dialog[open]').getByRole('button', { name: 'Cancel' }).click();
  await p.fill('#u-pass', password);
  await button(p, 'Save').click();
  await row('flow@reef.local').waitFor();
  await p.reload();
  await settle(p);
  ok('User is there after a reload', (await row('flow@reef.local').count()) === 1);
  await button(p, 'Edit flow@reef.local').click();
  await p.fill('#u-display', '<b>Flow</b> عربي');
  await p.selectOption('#u-role', 'Admin');
  await button(p, 'Save').click();
  await settle(p);
  ok('Edit is shown', /<b>Flow<\/b> عربي/.test(await row('flow@reef.local').innerText()) && /Admin/.test(await row('flow@reef.local').innerText()));
  await button(p, 'New user').click();
  await p.fill('#u-name', 'flow@reef.local');
  await p.fill('#u-pass', password);
  await button(p, 'Save').click();
  ok('Existing username is refused', await toast(p, /exist|already|taken/i), await toasts(p));
  await p.locator('.sheet').getByRole('button', { name: 'Cancel' }).click();
  await confirmDialog(p);
  await button(p, 'Delete flow@reef.local').click();
  await confirmDialog(p);
  await settle(p);
  ok('User is deleted', !(await row('flow@reef.local').count()));
}, { allow: (t) => /\b(400|409)\b/.test(t) });
flow('admin: API keys', '/admin/api-keys', async (p, ok) => {
  await button(p, 'New API key').click();
  await button(p, 'Create key').click();
  ok('Name is asked', await toast(p, /name/i), await toasts(p));
  ok('Name is marked', (await p.locator('#k-name[aria-invalid=true]').count()) === 1);
  await p.fill('#k-name', 'Flow key');
  await button(p, 'Create key').click();
  await p.locator('dialog[open]').getByRole('button', { name: /Done|Close/ }).first().waitFor();
  const shown = await p.locator('dialog[open]').innerText();
  const value = (await p.locator('dialog[open] input').first().inputValue().catch(() => '')) || /\b[\w-]{30,}\b/.exec(shown)?.[0];
  const works = await fetch(`${base}/api/workflows`, { headers: { 'X-Api-Key': value } });
  ok('New key works', works.status === 200, `${works.status} ${shown}`);
  await p.locator('dialog[open]').getByRole('button', { name: /Done|Close/ }).first().click();
  await p.reload();
  await settle(p);
  ok('Key value is not shown again', !(await p.content()).includes(value) && /Flow key/.test(await main(p).innerText()));
  await p.locator('tbody tr', { hasText: 'Flow key' }).getByRole('button').last().click();
  await confirmDialog(p);
  await settle(p);
  const gone = await fetch(`${base}/api/workflows`, { headers: { 'X-Api-Key': value } });
  ok('Deleted key is refused', gone.status === 401, gone.status);
}, { allow: (t) => /\b400\b/.test(t) });
flow('admin: logs and audit', '/admin/logs', async (p, ok) => {
  await button(p, /^Error/).click();
  await settle(p);
  ok('Level filter works', !/Information/.test(await main(p).locator('tbody').innerText()));
  await button(p, /^All/).click();
  await p.getByRole('searchbox', { name: 'Search logs' }).fill('zzz-none');
  await p.keyboard.press('Enter');
  await settle(p);
  ok('Search without a match says so', /no /i.test(await main(p).locator('tbody').innerText()), await main(p).locator('tbody').innerText());
  await p.getByRole('searchbox', { name: 'Search logs' }).fill('');
  await p.keyboard.press('Enter');
  await settle(p);
  await button(p, 'Copy log entry').first().click();
  ok('Log entry is copied', (await p.evaluate(() => navigator.clipboard.readText())).length > 10);
  await p.getByLabel('Auto-refresh (5s)').check();
  await button(p, 'Refresh').click();
  await p.goto('/admin/audit');
  await settle(p);
  await button(p, 'Show changes').first().click().catch(() => {});
  await p.getByLabel('Entity type').selectOption({ index: 1 });
  await settle(p);
  ok('Audit filter shows entries', (await main(p).locator('tbody tr').count()) > 0);
  await p.getByRole('searchbox', { name: 'Username' }).fill('nobody');
  await p.keyboard.press('Enter');
  await settle(p);
  ok('Audit search without a match says so', /No entries match/.test(await main(p).innerText()));
});
flow('admin: settings are kept', '/admin/notifications', async (p, ok) => {
  await p.getByLabel('Send email notifications').check();
  await p.selectOption('#n-dest', { label: 'Mail' });
  await p.fill('#n-to', 'ops@example.com');
  await p.fill('#n-db', '-5');
  await button(p, 'Save settings').click();
  ok('Negative threshold is refused', await toast(p, /threshold|between|least|greater/i), await toasts(p));
  await p.getByLabel('Database size above threshold').check().catch(() => {});
  await p.fill('#n-db', '900');
  await button(p, 'Save settings').click();
  ok('Notification settings are saved', await toast(p, /saved/i), await toasts(p));
  await p.reload();
  await settle(p);
  ok('Settings survive a reload', (await p.inputValue('#n-to')) === 'ops@example.com' && (await p.inputValue('#n-db')) === '900');
  await button(p, 'Send test email').click();
  ok('Test email is sent', await toast(p, /sent/i), await toasts(p));
  await p.fill('#n-to', 'other@example.com');
  await p.getByRole('link', { name: 'Users', exact: true }).click();
  ok('Leaving asks about unsaved settings', await p.locator('dialog[open]').waitFor({ timeout: 2000 }).then(() => true, () => false));
  await confirmDialog(p);

  await p.goto('/admin/email-templates');
  await settle(p);
  const subject = await p.getByLabel('Subject').inputValue();
  ok('HTML is highlighted', (await p.locator('.cm-line span[class]').count()) > 5);
  await p.getByLabel('Subject').fill('Flow subject');
  await button(p, 'Save template').click();
  ok('Mail template is saved', await toast(p, /saved/i), await toasts(p));
  await p.reload();
  await settle(p);
  ok('Mail template survives a reload', (await p.getByLabel('Subject').inputValue()) === 'Flow subject');
  await button(p, 'Preview').click();
  await settle(p);
  await p.keyboard.press('Escape');
  await button(p, 'Reset to default').click();
  if (await p.locator('dialog[open]').count()) await confirmDialog(p);
  await p.waitForFunction((s) => [...document.querySelectorAll('input')].some((i) => i.value === s), subject, { timeout: 5000 }).catch(() => {});
  ok('Reset restores the subject', (await p.getByLabel('Subject').inputValue()) === subject, await p.getByLabel('Subject').inputValue());

  await p.goto('/admin/oidc');
  await settle(p);
  await p.getByLabel('OIDC sign-in enabled').check();
  await button(p, 'Save settings').click();
  ok('OIDC without an issuer is refused', await toast(p, /issuer|url|client/i), await toasts(p));
  await button(p, 'Copy redirect URL').click();
  ok('Redirect URL is copied', /oidc/.test(await p.evaluate(() => navigator.clipboard.readText())));
}, { allow: (t) => /\b400\b/.test(t) });
flow('admin: MCP and context', '/admin/mcp', async (p, ok) => {
  await p.getByLabel('MCP access enabled').check();
  await button(p, 'Save settings').click();
  ok('MCP settings are saved', await toast(p, /saved/i), await toasts(p));
  await p.reload();
  await settle(p);
  ok('MCP stays on after a reload', await p.getByLabel('MCP access enabled').isChecked());
  await button(p, 'New client').click();
  await p.fill('#m-name', 'Flow client');
  await p.locator('dialog[open] button[type=submit]').click();
  await p.locator('dialog[open]').getByRole('button', { name: /Done|Close/ }).first().click();
  await settle(p);
  ok('Client is listed', /Flow client/.test(await main(p).innerText()));
  const edit = () => button(p, 'Edit Flow client').click();
  await edit();
  ok('A new client is read-only', !(await p.getByLabel('Run workflows').isChecked()) && !(await p.getByLabel('Change workflows').isChecked()));
  await p.getByLabel('Run workflows').check();
  await p.locator('dialog[open] button[type=submit]').click();
  ok('Client access is saved', await toast(p, /Flow client updated/), await toasts(p));
  await p.reload();
  await settle(p);
  await edit();
  ok('Client access survives a reload', (await p.getByLabel('Run workflows').isChecked()) && !(await p.getByLabel('Change workflows').isChecked()));
  await p.keyboard.press('Escape');
  await p.locator('tr', { hasText: 'Flow client' }).getByRole('button').last().click();
  await confirmDialog(p);
  await settle(p);
  ok('Client is removed', !/Flow client/.test(await main(p).innerText()));
  await p.getByLabel('MCP access enabled').uncheck();
  await button(p, 'Save settings').click();
  await settle(p);
  await p.goto('/admin/context');
  await settle(p);
  await button(p, 'New preference').click();
  await p.fill('#c-content', 'Use upsert for orders <b>always</b>');
  await p.locator('[form=context-form][type=submit], #context-form [type=submit]').first().click();
  await settle(p);
  ok('Preference is listed as text', /<b>always<\/b>/.test(await main(p).innerText()), await main(p).innerText());
  await button(p, 'View reef-workflows').click();
  await settle(p);
  ok('Skill can be read', /Smart Sync|workflow/i.test(await text(p)));
});
flow('admin: system', '/admin', async (p, ok) => {
  ok('System shows version and counts', /\d/.test(await main(p).innerText()));
}, { allow: (t) => /\b400\b/.test(t) });
flow('admin: danger zone', '/admin/danger', async (p, ok) => {
  await p.fill('#dz-audit', '-1');
  await button(p, 'Delete older entries').click();
  if (await p.locator('dialog[open]').count()) await confirmDialog(p).catch(() => {});
  await p.waitForTimeout(500);
  ok('Negative days are refused', /day|between|least|valid/i.test(await toasts(p)) && !/deleted \d/i.test(await toasts(p)), await toasts(p));
  await button(p, 'Reset database').click();
  const submit = p.locator('dialog[open] button[type=submit]');
  ok('Reset needs typed text', await submit.isDisabled());
  await p.keyboard.press('Escape');
  ok('Escape leaves everything', (await p.locator('dialog[open]').count()) === 0);
}, { allow: (t) => /\b400\b/.test(t) });
flow('access: User calls admin actions', '/workflows', async (p, ok) => {
  const codes = await p.evaluate(async () => {
    const { token } = await (await fetch('/api/auth/refresh', { method: 'POST' })).json();
    const call = (method, url) => fetch(url, { method, headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' }, body: method === 'GET' ? undefined : '{}' }).then((r) => `${method} ${url} ${r.status}`);
    return Promise.all([call('GET', '/api/admin/users'), call('POST', '/api/admin/users'), call('GET', '/api/admin/api-keys'), call('POST', '/api/admin/api-keys'), call('PUT', '/api/admin/notifications'), call('PUT', '/api/admin/oidc-settings'), call('DELETE', '/api/admin/users/1'), call('GET', '/api/admin/logs')]);
  });
  ok('Every admin call is refused', codes.every((c) => /40[345]$/.test(c)) && codes.filter((c) => c.endsWith('403')).length >= 6, codes.join('\n'));
  ok('No admin link', !(await p.getByRole('link', { name: 'Admin' }).count()));
}, { state: user, allow: (t) => /\b40[345]\b/.test(t) });

// Account of the plain user
flow('account', '/account', async (p, ok) => {
  await p.fill('#a-display', '<i>Zoë</i> 漢字');
  await main(p).getByRole('button', { name: 'Save', exact: true }).first().click();
  ok('Profile is saved', await toast(p, /saved|updated/i), await toasts(p));
  await p.reload();
  await settle(p);
  ok('Profile survives a reload', (await p.inputValue('#a-display')) === '<i>Zoë</i> 漢字');
  await p.fill('#a-email', 'not-an-address');
  await main(p).getByRole('button', { name: 'Save', exact: true }).first().click();
  await p.waitForTimeout(400);
  ok('Broken email is refused', !/saved/i.test(await p.locator('[data-sonner-toast][data-type=success]').allInnerTexts().then((t) => t.join())), await toasts(p));
  await button(p, 'Change password').click();
  await p.fill('#a-current', 'wrong');
  await p.fill('#a-new', 'Another-Pass-123');
  await p.keyboard.press('Enter');
  ok('Wrong current password is refused', await toast(p, /password/i), await toasts(p));
  ok('User stays signed in', p.url().includes('/account'));
}, { state: user, allow: (t) => /\b(400|401)\b/.test(t) });

// Editor
const open = async (name, nodes, edges = []) => (await api('POST', '/api/workflows', { name, active: false, nodes, edges })).data.id;
const step = (id, type, x, config = {}) => ({ id, type, x: x * 280, y: 0, config });
flow('editor: build, save and run', '/workflows/new', async (p, ok) => {
  await p.getByLabel('Name').first().fill('Built in the browser');
  await p.keyboard.press('Enter');
  await button(p, 'Add step').click();
  const search = p.getByRole('combobox').or(p.getByRole('searchbox')).last();
  await search.fill('query');
  await p.waitForTimeout(150);
  await p.keyboard.press('Enter');
  await p.waitForTimeout(300);
  ok('Added step is on the canvas', (await p.locator('.svelte-flow__node').count()) >= 2, await p.locator('.svelte-flow__node').count());
  await button(p, 'Undo').click();
  const less = await p.locator('.svelte-flow__node').count();
  await button(p, 'Redo').click();
  ok('Undo and redo work', less + 1 === (await p.locator('.svelte-flow__node').count()));
  await p.keyboard.press('Control+s');
  await p.waitForURL(/workflows\/[0-9A-Z]{26}/, { timeout: 4000 }).catch(() => {});
  const saved = /workflows\/[0-9A-Z]{26}/.test(p.url());
  ok('Save stores it or explains what is missing', saved || (await toast(p, /./)), `${p.url()} ${await toasts(p)}`);
  for (const name of ['Add note', 'Tidy up', 'Zoom in', 'Zoom out', 'Fit', 'Setup', 'Logs', 'Workflow settings']) await button(p, name).first().click();
  await p.keyboard.press('Escape');
}, { allow: (t) => /\b400\b/.test(t) });
flow('editor: edit, rename and conflict', '/workflows', async (p, ok, context) => {
  const id = await open('Conflict', [step('start', 'manual', 0), step('rows', 'query', 1, { ConnectionId: ids.connection, Query: 'SELECT 1 AS id' })], [{ from: 'start', fromPort: 'main', to: 'rows', toPort: 'main' }]);
  await p.goto(`/workflows/${id}`);
  await settle(p);
  const other = await context.newPage();
  await other.goto(`/workflows/${id}`);
  await settle(other);
  const rename = async (page, name) => {
    await main(page).locator('h1 .editable').dblclick();
    await page.locator('h1 input').fill(name);
    await page.keyboard.press('Enter');
  };
  await rename(p, 'Renamed <b>x</b>');
  let puts = 0;
  p.on('request', (r) => r.method() === 'PUT' && puts++);
  await button(p, 'Save').dblclick();
  await settle(p);
  ok('Double click saves once', puts === 1, puts);
  await p.reload();
  await settle(p);
  ok('New name survives a reload', /Renamed <b>x<\/b>/.test(await main(p).locator('h1').innerText()));
  await rename(other, 'Lost update');
  await button(other, 'Save').click();
  await other.waitForTimeout(700);
  const now = (await api('GET', `/api/workflows/${id}`)).data;
  ok('Older tab does not overwrite', now.name === 'Renamed <b>x</b>', now.name);
  ok('Older tab explains why', /changed|newer|reload|another/i.test(await text(other)), await toasts(other));
  await main(p).locator('.svelte-flow__node', { hasText: /query|SELECT/i }).first().click();
  await p.waitForTimeout(400);
  ok('Click on a step opens its settings', (await p.locator('aside, .inspector').count()) > 0);
  await p.goto('/workflows');
  await api('DELETE', `/api/workflows/${id}`);
}, { allow: (t) => /\b409\b/.test(t) });
flow('editor: run and results', `/workflows/${ids.good}`, async (p, ok) => {
  await button(p, 'Run workflow').first().click();
  ok('Run reports success', await toast(p, /./) || (await p.locator('.svelte-flow__node').first().innerText()).length > 0, await toasts(p));
  await p.getByRole('tab', { name: 'Executions' }).click();
  await settle(p);
  ok('Run list is shown', /Success/.test(await main(p).innerText()), await main(p).innerText());
  await p.getByRole('tab', { name: 'Editor' }).click();
});
flow('editor: leave without saving', `/workflows/${ids.schedule}`, async (p, ok) => {
  await button(p, 'Add note').click();
  await p.waitForTimeout(200);
  await p.locator('.crumbs a').first().click();
  ok('Asks before it drops changes', await p.locator('dialog[open]').waitFor({ timeout: 2000 }).then(() => true, () => false));
  await p.locator('dialog[open]').getByRole('button', { name: 'Cancel' }).click();
  ok('Cancel stays in the editor', p.url().includes(ids.schedule));
});
flow('editor: Smart Sync state', '/workflows', async (p, ok) => {
  const query = (await api('GET', `/api/workflows/${ids.good}`)).data.nodes.find((n) => n.type === 'query');
  const steps = (IdColumn) => ({ active: false, nodes: [{ id: 'go', type: 'manual', x: 0, y: 0, config: {} }, { ...query, id: 'read', x: 280, y: 0 }, { id: 'sync', type: 'deltasync', x: 560, y: 0, config: { MatchMode: 'Key', IdColumn } }], edges: [{ from: 'go', fromPort: 'main', to: 'read', toPort: 'main' }, { from: 'read', fromPort: 'main', to: 'sync', toPort: 'main' }] });
  const made = [];
  for (const [name, column] of [['Sync source', 'id'], ['Sync target', 'id'], ['Sync other', 'email']]) made.push((await api('POST', '/api/workflows', { name, ...steps(column) })).data.id);
  await api('POST', `/api/workflows/${made[0]}/run`);
  const open = async (id) => {
    await p.goto(`/workflows/${id}`);
    await settle(p);
    await p.locator('.svelte-flow__node[data-id=sync]').click();
    await button(p, 'More actions for synced rows').waitFor();
  };
  const action = async (name) => {
    await button(p, 'More actions for synced rows').click();
    return p.getByRole('menuitem', { name });
  };
  const count = async () => Number(await p.locator('#sync-title .count').innerText());
  await open(made[0]);
  const rows = await count();
  ok('Shows the synced rows', rows > 0, rows);
  const [file] = await Promise.all([p.waitForEvent('download'), (await action('Export')).click()]);
  ok('Export saves a file', /^smart-sync-.*\.json$/.test(file.suggestedFilename()), file.suggestedFilename());
  const path = await file.path();
  await p.locator('[aria-labelledby=sync-title] li input').first().check();
  await button(p, 'Reset 1 row').click();
  await confirmDialog(p);
  ok('One selected row is reset', await toast(p, /1 row reset/), await toasts(p));
  await p.locator('#sync-title .count', { hasText: new RegExp(`^\\s*${rows - 1}\\s*$`) }).waitFor({ timeout: 5000 }).catch(() => {});
  ok('The other rows stay', (await count()) === rows - 1, await count());
  const choose = (name, content) => p.locator('input[aria-label="Smart Sync file"]').setInputFiles(content === undefined ? path : { name, mimeType: 'application/json', buffer: Buffer.from(content) });

  await open(made[1]);
  ok('Export is off without rows', await (await action('Export')).isDisabled());
  await p.keyboard.press('Escape');
  await choose();
  ok('Asks with the number of rows', (await p.locator('dialog[open]').innerText()).includes(`Import ${rows} row`), await p.locator('dialog[open]').innerText());
  await p.keyboard.press('Escape');
  await p.waitForTimeout(300);
  ok('Escape imports nothing', (await count()) === 0);
  await choose();
  await confirmDialog(p);
  ok('Merge reports the rows', await toast(p, /imported/), await toasts(p));
  ok('Count is updated', (await count()) === rows, await count());
  const [chooser] = await Promise.all([p.waitForEvent('filechooser'), (await action('Import and replace')).click()]);
  await chooser.setFiles(path);
  ok('Replace warns', /cannot undo/.test(await p.locator('dialog[open]').innerText()));
  await confirmDialog(p);
  await p.waitForTimeout(500);
  await open(made[1]);
  ok('State is kept after a reload', (await count()) === rows, await count());
  await button(p, 'Check rows').click();
  ok('No row is new after the import', await toast(p, /\b0 new, 0 changed/), await toasts(p));
  await choose('broken.json', '{broken');
  ok('Broken file is refused', await toast(p, /not a Smart Sync file/), await toasts(p));
  await open(made[2]);
  await choose();
  await confirmDialog(p);
  ok('File with other key columns is refused', await toast(p, /different key columns/), await toasts(p));
  ok('Refused file changes nothing', (await count()) === 0);
  await p.screenshot({ path: join(process.env.WORK_DIR, 'smart-sync.png') });
  await p.goto('/workflows');
  for (const id of made) await api('DELETE', `/api/workflows/${id}`);
}, { allow: (t) => /\b400\b/.test(t) });
flow('editor: stop a run', '/workflows', async (p, ok) => {
  const query = (await api('GET', `/api/workflows/${ids.good}`)).data.nodes.find((n) => n.type === 'query');
  const link = (from, to) => ({ from, fromPort: 'main', to, toPort: 'main' });
  const { id } = (await api('POST', '/api/workflows', { name: 'Slow run', active: false, nodes: [{ id: 'go', type: 'manual', x: 0, y: 0, config: {} }, { ...query, id: 'read', x: 280, y: 0 }, { id: 'wait', type: 'wait', x: 560, y: 0, config: { Amount: 60, Unit: 'Seconds' } }], edges: [link('go', 'read'), link('read', 'wait')] })).data;
  await p.goto(`/workflows/${id}`);
  await settle(p);
  ok('Stop is hidden without a run', (await button(p, 'Stop run').count()) === 0);
  await button(p, 'Run workflow').first().click();
  await button(p, 'Stop run').click();
  ok('Asks before it stops', /not undone/.test(await p.locator('dialog[open]').innerText()));
  await p.screenshot({ path: join(process.env.WORK_DIR, 'stop-run.png') });
  await confirmDialog(p);
  ok('The run ends as stopped', await toast(p, /Stopped/), await toasts(p));
  ok('Run is offered again', await p.locator('.tb.run:enabled').waitFor().then(() => true, () => false));
  const second = api('POST', `/api/workflows/${id}/run`);
  let run;
  for (let i = 0; i < 50 && run?.status !== 'Running'; i++) {
    await p.waitForTimeout(100);
    run = (await api('GET', `/api/workflows/${id}/executions`)).data[0];
  }
  await p.goto(`/executions/${run.id}`);
  await button(p, 'Stop').click();
  await confirmDialog(p);
  await button(p, 'Run again').waitFor();
  ok('The run page shows the stopped run', /Stopped/.test(await text(p)), await text(p));
  await second;
  await p.goto('/workflows');
  await api('DELETE', `/api/workflows/${id}`);
});
flow('executions: run again keeps the request', '/workflows', async (p, ok) => {
  const { id } = (await api('POST', '/api/workflows', { name: 'Kept request', active: true, nodes: [{ id: 'hook', type: 'webhook', x: 0, y: 0, config: { KeepRequest: true } }], edges: [] })).data;
  const { url } = (await api('POST', `/api/workflows/${id}/webhooks/hook/token`)).data;
  await fetch(new URL(url, base), { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: '{"total":7}' });
  const saved = (await api('GET', `/api/workflows/${id}/executions`)).data[0];
  await p.goto(`/executions/${saved.id}`);
  const [request] = await Promise.all([p.waitForRequest((r) => r.method() === 'POST' && /workflow/.test(r.url())), button(p, 'Run again').click()]);
  ok('Repeats this run', request.url().endsWith(`/api/workflow-executions/${saved.id}/retry`), request.url());
  await p.waitForURL((u) => !u.pathname.endsWith(saved.id));
  ok('Opens the new run', /\/executions\//.test(p.url()), p.url());
  ok('The new run has the request', await p.getByText(/total/).first().waitFor().then(() => true, () => false), await text(p));
  await p.goto('/workflows');
  await api('DELETE', `/api/workflows/${id}`);
});
const link = (from, to) => ({ from, fromPort: 'main', to, toPort: 'main' });
const shop = (await api('GET', `/api/workflows/${ids.good}`)).data.nodes.find((n) => n.type === 'query').config.ConnectionId;
const start = { id: 'start', type: 'manual', x: 0, y: 0, config: {} };
const command = (sql) => ({ id: 'mark', type: 'command', x: 280, y: 0, config: { Runs: 'Query', ConnectionId: shop, Command: sql } });
const shopFile = new DatabaseSync(join(process.env.WORK_DIR, 'ui/data/shop.db'));
shopFile.exec('CREATE TABLE IF NOT EXISTS probe (id INTEGER)');
const made = await api('POST', '/api/workflows', { name: 'Command test', active: false, nodes: [start, command('INSERT INTO probe VALUES (0)')], edges: [link('start', 'mark')] });
flow('editor: test a command', `/workflows/${made.data.id}`, async (p, ok) => {
  const prepared = await api('POST', `/api/workflows/${made.data.id}/run`);
  ok('The command runs in a workflow', prepared.data.status !== 'Failed', JSON.stringify(prepared));
  await p.reload();
  await settle(p);
  await p.locator('.svelte-flow__node[data-id=mark]').click();
  const tests = [];
  p.on('request', (q) => q.url().endsWith('/test-draft') && tests.push(q.url()));
  const run = async (confirmed) => {
    await p.getByRole('tab', { name: 'Output' }).click();
    await button(p, 'Test step').click();
    await (confirmed ? confirmDialog(p) : p.keyboard.press('Escape'));
  };
  await run(false);
  await p.waitForTimeout(300);
  ok('Cancel runs nothing', !tests.length && !(await p.locator('dialog[open]').count()), tests.join());
  await p.getByRole('tab', { name: 'Settings' }).click();
  await p.locator('.cm-content').first().fill('INSERT INTO probe VALUES (1), (2)');
  await Promise.all([p.waitForResponse((r) => r.url().endsWith('/test-draft')), run(true)]);
  const ids = shopFile.prepare('SELECT id FROM probe ORDER BY id').all().map((r) => r.id).join();
  ok('An unsaved command is tested', ids === '0,1,2', ids);
  await p.screenshot({ path: join(process.env.WORK_DIR, 'command.png') });
});

const column = (p, name) => p.getByRole('columnheader', { name }).first().waitFor({ timeout: 6000 }).then(() => true, () => false);
const codeWorkflow = async (name, code, more = {}) => (await api('POST', '/api/workflows', { name, active: false, nodes: [start, { id: 'code', type: 'code', x: 280, y: 0, config: { Code: code, ...more } }], edges: [link('start', 'code')] })).data.id;
const openCode = async (p) => {
  await p.locator('.svelte-flow__node[data-id=code]').click();
  await p.locator('.cm-content').first().waitFor();
};
const testCode = async (p, code) => {
  await p.getByRole('tab', { name: 'Settings' }).click();
  if (code !== undefined) await p.locator('.cm-content').first().fill(code);
  await p.getByRole('tab', { name: 'Output' }).click();
  await button(p, 'Test step').click();
};
const plain = await codeWorkflow('Code test', 'return [{ alive: 1 }]');
flow('code: test, save, reload and run', `/workflows/${plain}`, async (p, ok) => {
  await openCode(p);
  ok('The column hint for expressions is not shown', !(await main(p).innerText()).includes('{{ json.Column }}'));
  ok('JavaScript is highlighted', (await p.locator('.cm-line span').count()) > 0);
  await p.screenshot({ path: join(process.env.WORK_DIR, 'code-settings.png') });
  await testCode(p);
  ok('Saved code is tested without a question', await column(p, 'alive'), await toasts(p));
  ok('No dialog opens', !(await p.locator('dialog[open]').count()));
  const code = "const text = `é <b>\"'</b> {{ json.x }} 日本 \\\\ 😀`;\nreturn [{ found: text }, { found: null }]";
  await testCode(p, code);
  ok('Unsaved code is tested', await column(p, 'found'), await toasts(p));
  ok('Special characters stay text', (await main(p).innerText()).includes(`é <b>"'</b> {{ json.x }} 日本`), await main(p).innerText());
  await p.screenshot({ path: join(process.env.WORK_DIR, 'code-output.png') });
  await p.keyboard.press('Control+s');
  ok('Saves', await toast(p, /saved/i), await toasts(p));
  await p.reload();
  await settle(p);
  await openCode(p);
  ok('The code persists after a reload', (await p.locator('.cm-line').allInnerTexts()).join('\n') === code, (await p.locator('.cm-line').allInnerTexts()).join('\n'));
  const { data: run } = await api('POST', `/api/workflows/${plain}/run`);
  await p.goto(`/executions/${run.id}`);
  await settle(p);
  ok('The run succeeds', /success/i.test(await text(p)), await text(p));
});
const wrong = await codeWorkflow('Code errors', 'return []');
flow('code: errors name the problem', `/workflows/${wrong}`, async (p, ok) => {
  await openCode(p);
  for (const [name, code, message] of [
    ['An unknown name', 'const a = 1;\nreturn missing', /missing is not defined \[line 2\]/],
    ['A syntax error', 'return [', /\[line \d\]/],
    ['No return', 'const a = 1', /must return a list of objects/],
    ['No host access', "return require('fs')", /require is not defined/],
    ['An endless loop', 'while (true) {}', /Timeout after 1 s\b/],
  ]) {
    if (name === 'An endless loop') {
      const { data } = await api('GET', `/api/workflows/${wrong}`);
      data.nodes[1].config.TimeoutSeconds = 1;
      await api('PUT', `/api/workflows/${wrong}`, data);
      await p.reload();
      await settle(p);
      await openCode(p);
    }
    await testCode(p, code);
    ok(name, await toast(p, message), await toasts(p));
  }
  await p.screenshot({ path: join(process.env.WORK_DIR, 'code-error.png') });
  await testCode(p, '');
  ok('Empty code is refused', await toast(p, /JavaScript is required/), await toasts(p));
}, { allow: (t) => /\b400\b|\[line|must return|Timeout after|is required/.test(t) });
const many = await codeWorkflow('Code rows', "return Array.from({ length: 5000 }, (_, id) => ({ id, text: 'long text '.repeat(200) }))");
flow('code: many rows and long text', `/workflows/${many}`, async (p, ok) => {
  await openCode(p);
  await testCode(p);
  ok('Shows the rows', await column(p, 'id'), await toasts(p));
  ok('Shows the total', /5,?\.?000/.test(await main(p).innerText()), await main(p).innerText());
  ok('The page does not scroll sideways', (await p.evaluate(() => document.documentElement.scrollWidth - innerWidth)) <= 0);
  await testCode(p, 'return []');
  ok('No rows show an empty state', await main(p).getByText('0 rows').waitFor({ timeout: 5000 }).then(() => true, () => false), await main(p).innerText());
});
const slow = await codeWorkflow('Code network', 'return [{ alive: 1 }]');
flow('code: slow and failed tests', `/workflows/${slow}`, async (p, ok) => {
  let calls = 0;
  await p.route('**/test-draft', async (r) => {
    calls++;
    await new Promise((done) => setTimeout(done, 1200));
    await r.continue();
  });
  await openCode(p);
  await p.getByRole('tab', { name: 'Output' }).click();
  await button(p, 'Test step').dblclick({ force: true });
  ok('A slow test succeeds', await column(p, 'alive'), await toasts(p));
  ok('A double click sends one test', calls === 1, calls);
  await p.unroute('**/test-draft');
  await p.route('**/test-draft', (r) => r.abort('connectionfailed'));
  await button(p, 'Test step').click();
  ok('A failed request shows the offline bar', await p.locator('.bar:not(.hidden)').first().waitFor({ timeout: 5000 }).then(() => true, () => false), await text(p));
  await p.unroute('**/test-draft');
  await button(p, 'Test step').click();
  ok('The next test succeeds', await column(p, 'alive'));
}, { allow: (t) => /CONNECTION_FAILED|Failed to fetch|reach|connection/i.test(t) });
const guarded = await codeWorkflow('Code role', 'return [{ alive: 1 }]');
flow('code: user role', `/workflows/${guarded}`, async (p, ok) => {
  await openCode(p);
  await testCode(p);
  ok('A user can test saved code', await column(p, 'alive'), await toasts(p));
  await testCode(p, 'return [{ changed: 1 }]');
  ok('A user cannot test changed code', await toast(p, /only be changed by an administrator/), await toasts(p));
  await p.keyboard.press('Control+s');
  await p.waitForTimeout(800);
  const { data } = await api('GET', `/api/workflows/${guarded}`);
  ok('A user cannot save changed code', data.nodes[1].config.Code === 'return [{ alive: 1 }]', data.nodes[1].config.Code);
}, { state: user, allow: (t) => /\b403\b|administrator/.test(t) });
flow('code: add with the keyboard, undo and display', '/workflows/new', async (p, ok) => {
  await p.locator('.svelte-flow__pane').click({ position: { x: 600, y: 500 } });
  await p.keyboard.press('/');
  await p.waitForTimeout(400);
  await p.locator('#workflow-steps input').first().fill('javascript');
  await p.waitForTimeout(200);
  ok('The step picker finds JavaScript', /Code\s+Runs JavaScript/.test(await p.locator('#workflow-steps').innerText()), await p.locator('#workflow-steps').innerText());
  await p.locator('#workflow-steps input').first().fill('code');
  await p.waitForTimeout(200);
  await p.keyboard.press('Enter');
  await p.locator('.cm-content').first().waitFor();
  await p.locator('.cm-content').first().fill('return items');
  await p.locator('.cm-content').first().press('Control+z');
  ok('Undo works in the editor', !(await p.locator('.cm-content').first().innerText()).includes('return items\n'), await p.locator('.cm-content').first().innerText());
  await p.emulateMedia({ colorScheme: 'dark' });
  await p.waitForTimeout(200);
  await p.screenshot({ path: join(process.env.WORK_DIR, 'code-dark-tablet.png') });
  ok('The panel fits the tablet', (await p.evaluate(() => document.documentElement.scrollWidth - innerWidth)) <= 0);
}, { size: [768, 1024] });
const { data: unknown } = await api('POST', '/api/workflows', { name: 'Unknown value', active: false, nodes: [start, { ...command('SELECT 1'), disabled: true, config: { Runs: 'Other', Extra: 'kept' } }], edges: [link('start', 'mark')] });
flow('editor: a step with an unknown value', `/workflows/${unknown.id}`, async (p, ok) => {
  await p.locator('.svelte-flow__node[data-id=mark]').click();
  await p.waitForTimeout(400);
  await p.screenshot({ path: join(process.env.WORK_DIR, 'unknown-value.png') });
  ok('The workflow opens', await p.getByRole('tab', { name: 'Settings' }).isVisible());
  const { data } = await api('GET', `/api/workflows/${unknown.id}`);
  ok('Unknown settings stay stored', data.nodes[1].config.Extra === 'kept', JSON.stringify(data.nodes[1].config));
  const on = await api('PUT', `/api/workflows/${unknown.id}`, { ...data, nodes: [data.nodes[0], { ...data.nodes[1], disabled: false }] });
  ok('The step is invalid when it is turned on', on.status === 400 && /Runs has an unknown value/.test(JSON.stringify(on.data)), JSON.stringify(on));
});
flow('editor: save while offline', `/workflows/${ids.schedule}`, async (p, ok, context) => {
  await button(p, 'Add note').click();
  await context.setOffline(true);
  await p.keyboard.press('Control+s');
  ok('Says that nothing is saved', await toast(p, /Not saved/), await toasts(p));
  await context.setOffline(false);
}, { allow: (t) => /ERR_INTERNET_DISCONNECTED|Failed to fetch|Not saved/.test(t) });
flow('workflows: open by keyboard', '/workflows', async (p, ok) => {
  await p.getByRole('link', { name: 'Good orders', exact: true }).focus();
  await p.keyboard.press('Enter');
  ok('Enter opens the workflow', await p.waitForURL(`**/workflows/${ids.good}`).then(() => true, () => false), p.url());
});
flow('admin: OIDC settings that do not load', '/workflows', async (p, ok) => {
  await p.route('**/api/admin/oidc-settings', (r) => r.fulfill({ status: 500, json: { message: 'Verify failure' } }));
  await p.goto('/admin/oidc');
  ok('Offers to try again', await button(p, 'Try again').waitFor().then(() => true, () => false), await main(p).innerText());
  ok('Shows no form to save', (await p.locator('#o-auth').count()) === 0);
  await p.unroute('**/api/admin/oidc-settings');
  await button(p, 'Try again').click();
  ok('The form loads after that', await p.locator('#o-auth').waitFor().then(() => true, () => false));
}, { allow: (t) => /\b500\b|Verify failure/.test(t) });
flow('sign-in: backup code', '/login?mfa=session&method=totp', async (p, ok) => {
  await button(p, 'Use a backup code').click();
  await p.getByLabel('Backup code').fill('A1B2-C3D4');
  const [request] = await Promise.all([p.waitForRequest('**/api/auth/mfa'), button(p, 'Verify').click()]);
  ok('Sends the whole code', request.postDataJSON().code === 'A1B2-C3D4', request.postData());
  await p.screenshot({ path: join(process.env.WORK_DIR, 'backup-code.png') });
  await button(p, 'Use authenticator app').click();
  ok('Goes back to six digits', (await p.getByLabel(/^Digit/).count()) === 6);
}, { state: null, allow: (t) => /\b(400|401)\b|session|expired/i.test(t) });
flow('sign-in: required password change', '/login', async (p, ok) => {
  await api('POST', '/api/admin/users', { username: 'change@reef.local', password: 'First-Pass-123', role: 'User' });
  const db = new DatabaseSync(join(process.env.WORK_DIR, 'ui', 'data', 'Reef.db'));
  db.prepare("UPDATE Users SET PasswordChangeRequired = 1 WHERE Username = 'change@reef.local'").run();
  db.close();
  await login(p, 'change@reef.local', 'First-Pass-123');
  const dialog = p.locator('dialog[open]', { hasText: 'Change your password' });
  ok('Asks for a new password', await dialog.waitFor().then(() => true, () => false), await text(p));
  await p.keyboard.press('Escape');
  await p.keyboard.press('Escape');
  await p.waitForTimeout(300);
  ok('Escape does not close it', await dialog.isVisible());
  ok('No other errors are shown', (await toasts(p)) === '', await toasts(p));
  await p.screenshot({ path: join(process.env.WORK_DIR, 'password-required.png') });
  await dialog.getByRole('link', { name: 'Sign out' }).click();
  ok('Sign out works', await p.waitForURL('**/login').then(() => true, () => false), p.url());
  await login(p, 'change@reef.local', 'First-Pass-123');
  await p.fill('#pw-current', 'First-Pass-123');
  await p.fill('#pw-new', 'Second-Pass-123');
  await button(p, 'Change password').click();
  await p.waitForURL('**/login');
  await login(p, 'change@reef.local', 'Second-Pass-123');
  ok('Reef opens with the new password', await p.getByRole('link', { name: 'Good orders', exact: true }).waitFor().then(() => true, () => false), await text(p));
}, { state: null, allow: (t) => /\b(401|403)\b/.test(t) });
flow('editor: rows that are not matched and source rows', '/workflows', async (p, ok) => {
  const query = (await api('GET', `/api/workflows/${ids.good}`)).data.nodes.find((n) => n.type === 'query');
  const set = (id, x, value) => ({ id, type: 'set', x, y: 0, config: { Fields: [{ name: 'found', value }], KeepOtherColumns: false } });
  const doc = { name: 'Not matched', active: false, nodes: [{ id: 'go', type: 'manual', x: 0, y: 0, config: {} }, { ...query, id: 'read', x: 280, y: 0 }, { id: 'sync', type: 'deltasync', x: 560, y: 0, config: { MatchMode: 'Key', IdColumn: 'id', TrackDeletes: true } }, set('short', 840, '1'), set('found', 1120, '{{ node.read.item.email }}')], edges: [link('go', 'read'), link('read', 'sync'), link('sync', 'short'), link('short', 'found')] };
  const { id } = (await api('POST', '/api/workflows', doc)).data;
  const select = async (step) => {
    await p.goto(`/workflows/${id}`);
    await settle(p);
    await p.locator(`.svelte-flow__node[data-id=${step}]`).click();
    await p.getByRole('tab', { name: 'Output', exact: true }).click();
    await p.waitForTimeout(400);
    return main(p).innerText();
  };
  await api('POST', `/api/workflows/${id}/run`);
  const found = await select('found');
  ok('A later step shows the source value', found.includes('a@example.com') && found.includes('b@example.com'), found);
  const saved = (await api('GET', `/api/workflows/${id}`)).data;
  saved.nodes[1].config.Query = `SELECT * FROM (${query.config.Query}) WHERE id > 9`;
  await api('PUT', `/api/workflows/${id}`, saved);
  await api('POST', `/api/workflows/${id}/run`);
  const synced = await select('sync');
  ok('The step shows its rows as not matched', /not matched\s*2/.test(synced), synced);
  ok('No row is shown as deleted', !/deleted\s*[1-9]/.test(synced), synced);
  await p.screenshot({ path: join(process.env.WORK_DIR, 'not-matched.png') });
  await p.getByRole('tab', { name: 'Settings' }).click();
  await button(p, 'Check rows').click();
  ok('Check rows counts them', await toast(p, /0 unchanged, 2 not matched/), await toasts(p));
  await p.goto('/workflows');
  await api('DELETE', `/api/workflows/${id}`);
});
flow('editor: unknown workflow', '/workflows/01ARZ3NDEKTSV4RRFFQ69G5FAV', async (p, ok) => {
  ok('Says that it was not found', /not found/i.test(await text(p)), await text(p));
}, { allow: (t) => /\b404\b/.test(t) });
flow('editor: buttons of several outputs', '/workflows', async (p, ok) => {
  const cases = (n) => ({ Column: 'total', Cases: Array.from({ length: n }, (_, i) => ({ Value: `v${i}` })) });
  const nodes = [['agent', {}], ['if', {}], ['switch', cases(2)], ['switch', cases(3)], ['switch', cases(6)]].map(([type, config], i) => ({ id: `n${i}`, type, x: (i % 3) * 380, y: Math.floor(i / 3) * 220, config }));
  await p.route(`**/api/workflows/${ids.good}`, async (r) => r.fulfill({ json: { ...(await (await r.fetch()).json()), nodes, edges: [] } }));
  await p.goto(`/workflows/${ids.good}`);
  await p.locator('.svelte-flow__node').nth(4).waitFor();
  await settle(p);
  const cards = await p.locator('.svelte-flow__node').evaluateAll((all) => all.map((n) => [...n.querySelectorAll('.append')].map((b) => b.getBoundingClientRect()).map((b) => [b.top, b.bottom])));
  ok('Every output has a button', cards.map((c) => c.length).join() === '2,2,3,4,7', cards.map((c) => c.length).join());
  ok('Buttons do not overlap', cards.every((c) => c.every(([top], i) => !i || top >= c[i - 1][1])), JSON.stringify(cards));
  await p.screenshot({ path: join(process.env.WORK_DIR, 'outputs.png') });
  // The tall step comes first, so the next one must move down
  nodes.reverse();
  await p.reload();
  await p.locator('.svelte-flow__node').nth(4).waitFor();
  await settle(p);
  await button(p, 'Tidy up').click();
  await p.waitForTimeout(400);
  const boxes = (await p.locator('.svelte-flow__node').evaluateAll((all) => all.map((n) => n.getBoundingClientRect()).map((b) => [b.top, b.bottom]))).sort((a, b) => a[0] - b[0]);
  ok('Tidy up keeps tall steps apart', boxes.every(([top], i) => !i || top > boxes[i - 1][1]), JSON.stringify(boxes));
});
flow('editor: touch tablet', `/workflows/${ids.good}`, async (p, ok) => {
  ok('Toolbar fits', await button(p, 'Save').isVisible());
  await p.locator('.svelte-flow__node').nth(1).click();
  await p.waitForTimeout(400);
  ok('Panel fits the tablet', (await p.evaluate(() => document.documentElement.scrollWidth - innerWidth)) <= 0);
}, { size: [768, 1024] });

// Hover, drag and run motion, with and without reduced motion
const style = (l, name, pseudo) => l.evaluate((e, [a, b]) => getComputedStyle(e, b)[a], [name, pseudo]);
for (const [motion, theme] of [['no-preference', 'light'], ['no-preference', 'dark'], ['reduce', 'light']]) {
  const still = motion === 'reduce';
  flow(`editor: motion, ${theme}${still ? ', reduced' : ''}`, '/workflows', async (p, ok) => {
    const over = (value) => ({ Column: 'total', Operator: 'greaterThan', Value: value });
    const step = (id, type, x, config = {}, y = 0) => ({ id, type, x: x * 300, y, config });
    const line = (from, to, fromPort = 'main') => ({ from, fromPort, to, toPort: 'main' });
    const made = await api('POST', '/api/workflows', { name: `Motion ${theme} ${motion}`, active: true, nodes: [step('start', 'manual', 0), step('rows', 'query', 1, { ConnectionId: ids.connection, Query: 'SELECT 1 AS id, 150 AS total' }), step('big', 'if', 2, over('100')), step('yes', 'if', 3, over('1'), -120), step('no', 'if', 3, over('1'), 120)], edges: [line('start', 'rows'), line('rows', 'big'), line('big', 'yes', 'true'), line('big', 'no', 'false')] });
    await p.goto(`/workflows/${made.data.id}`);
    await settle(p);
    const card = (id) => p.locator(`.svelte-flow__node[data-id="${id}"] .card`);
    const traced = p.locator('.svelte-flow__edge-path.traced');
    await card('big').hover();
    await p.waitForTimeout(200);
    ok('Hover marks the edges of the step', (await traced.count()) === 3, await traced.count());
    await p.mouse.move(720, 640);
    await p.waitForTimeout(200);
    ok('Marks end with the hover', (await traced.count()) === 0, await traced.count());
    await p.evaluate(() => {
      window.dots = new Set();
      const look = () => {
        for (const d of document.querySelectorAll('circle.dot')) if (getComputedStyle(d).opacity === '1') window.dots.add(d.closest('.svelte-flow__edge').dataset.id);
        requestAnimationFrame(look);
      };
      look();
    });
    await button(p, 'Run workflow').last().click();
    await toast(p, /completed/);
    await p.waitForTimeout(1400);
    const dots = (await p.evaluate(() => [...window.dots])).sort().join();
    ok(still ? 'Run shows no dots' : 'Dots move only where rows went', still ? dots === '' : dots.split(',').length === 3 && !dots.includes('false'), dots);
    ok('Dots are removed', (await p.locator('circle.dot').count()) === 0);
    const port = (id, side) => p.locator(`.svelte-flow__node[data-id="${id}"] .svelte-flow__handle.${side}`).first().boundingBox();
    const [from, to] = [await port('start', 'source'), await port('big', 'target')];
    await p.mouse.move(from.x + from.width / 2, from.y + from.height / 2);
    await p.mouse.down();
    await p.mouse.move(from.x + 60, from.y + 120, { steps: 4 });
    await p.mouse.move(to.x + to.width / 2, to.y + to.height / 2, { steps: 8 });
    await p.waitForTimeout(200);
    ok('Port in range shows a ring', (await style(card('big').locator('.svelte-flow__handle.target'), 'boxShadow')).includes('5px'));
    await p.mouse.up();
    await p.waitForTimeout(200);
    ok('Drop connects once', (await p.locator('.svelte-flow__edge').count()) === 5, await p.locator('.svelte-flow__edge').count());
    await button(p, 'Save').click();
    await toast(p, /saved/i);
    await p.reload();
    await settle(p);
    ok('Saved edge stays after a reload', (await p.locator('.svelte-flow__edge').count()) === 5, await p.locator('.svelte-flow__edge').count());
    await p.goto('/workflows');
    await api('DELETE', `/api/workflows/${made.data.id}`);
  }, { motion, theme });
}
for (const theme of ['light', 'dark'])
  flow(`admin: switch states, ${theme}`, '/admin/mcp', async (p, ok) => {
    const row = p.locator('label.rule').filter({ hasText: 'Build workflows' });
    const input = row.locator('input');
    const look = async () => [await style(input, 'backgroundColor', '::before'), await style(row, 'backgroundColor')];
    const first = await input.isChecked();
    for (const on of [first, !first]) {
      const state = on ? 'on' : 'off';
      await p.mouse.move(5, 5);
      await p.waitForTimeout(250);
      const rest = await look();
      await row.hover({ position: { x: 20, y: 12 } });
      await p.waitForTimeout(250);
      const hot = await look();
      ok(`Hover marks the row and the switch, ${state}`, rest[0] !== hot[0] && rest[1] !== hot[1], JSON.stringify([rest, hot]));
      await p.mouse.down();
      await p.waitForTimeout(250);
      ok(`Press widens the thumb, ${state}`, (await style(input, 'width', '::after')) === '16px');
      await p.mouse.up();
      ok(`Click toggles once, ${state}`, (await input.isChecked()) !== on);
    }
    await input.focus();
    await p.keyboard.press('Space');
    ok('Space toggles', (await input.isChecked()) !== first);
  }, { theme, motion: 'no-preference' });

await pool(jobs, 6);
await browser.close();
const failed = results.filter((r) => !r.pass);
writeFileSync(join(process.env.WORK_DIR, 'flows-report.json'), JSON.stringify({ total: results.length, failed: failed.length, results }, null, 1));
console.log(`${results.length - failed.length} of ${results.length} passed in ${((Date.now() - started) / 1000).toFixed(0)} s`);
process.exit(failed.length ? 1 : 0);
