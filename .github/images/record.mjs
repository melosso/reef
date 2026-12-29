import assert from 'node:assert/strict';
import { chromium } from 'playwright';

const { WORK, BASE_URL } = process.env;
const fps = 25;
const view = { width: 1200, height: 742 };

const browser = await chromium.launch();
const context = await browser.newContext({
    viewport: view,
    deviceScaleFactor: 2,
    colorScheme: 'light',
    reducedMotion: 'reduce'
});
context.setDefaultTimeout(5000);
const signIn = await context.request.post(`${BASE_URL}/api/auth/login`, {
    data: { username: 'admin@reef.local', password: 'reef-dev-password' }
});
assert.ok(signIn.ok(), `sign in: ${signIn.status()}`);
const { token } = await signIn.json();
await context.addInitScript((value) => {
    localStorage.setItem('reef_token', value);
    localStorage.setItem('reef_username', 'admin@reef.local');
    localStorage.setItem('reef_role', 'Admin');
}, token);
// the tip of the clicked button stays over the panel
await context.addInitScript(() => {
    const sheet = new CSSStyleSheet();
    sheet.replaceSync('#reef-tip { display: none }');
    document.adoptedStyleSheets = [sheet];
});
const page = await context.newPage();

let now = 0;
const shots = [];
const moves = [{ from: 0, to: 0, x: 640, y: 560 }];
const clicks = [];
const zooms = [{ from: 0, to: 0, scale: 1, x: 600, y: 371 }];

const hold = (ms) => (now += ms);
const snap = async (fade = 0, settle = 250) => {
    await page.waitForTimeout(settle);
    shots.push({ at: now, fade, png: (await page.screenshot()).toString('base64') });
};
const zoom = (scale, x, y, ms) => zooms.push({ from: now, to: now + ms, scale, x, y });
const moveTo = async (target, ms = 640) => {
    const box = await target.boundingBox();
    const x = box.x + Math.min(box.width / 2, 120);
    const y = box.y + box.height / 2;
    moves.push({ from: now, to: now + ms, x, y });
    hold(ms);
    await page.mouse.move(x, y);
    await snap(80);
    hold(120);
};
const click = async (target, fade = 160, settle = 500) => {
    await moveTo(target);
    clicks.push(now);
    await target.click();
    hold(100);
    await snap(fade, settle);
};
const type = async (text, pace = 64) => {
    for (const key of text) {
        await page.keyboard.type(key);
        hold(pace);
        await snap(0, 60);
    }
};

const button = (name) => page.getByRole('button', { name, exact: true }).and(page.locator(':visible')).first();
const headers = { Authorization: `Bearer ${token}` };
const response = await context.request.get(`${BASE_URL}/api/workflows`, { headers });
assert.ok(response.ok(), `workflows: ${response.status()}`);
const workflows = await response.json();
const clearToasts = () => page.locator('[data-sonner-toast]').evaluateAll((toasts) => toasts.forEach((toast) => (toast.style.display = 'none')));

// Stills: the seeded demo
const stills = {};
const still = async (name, path, prepare) => {
    await page.goto(BASE_URL + path);
    await page.waitForTimeout(1500);
    await prepare?.();
    stills[name] = (await page.screenshot()).toString('base64');
};
const orderImport = workflows.find((workflow) => workflow.name === 'ERP order import').id;
const imported = await context.request.post(`${BASE_URL}/api/workflows/${orderImport}/run?trigger=received`, { headers });
assert.equal((await imported.json()).status, 'Success');
await page.setViewportSize({ width: 1280, height: 815 });
await still('screenshot-site', `/workflows/${orderImport}`);
await page.setViewportSize({ width: 1440, height: 890 });
await still('screenshot', `/workflows/${orderImport}`);
await page.setViewportSize(view);
await still('screenshot-approval', '/inbox', async () => {
    await page.getByText('Approve purchase orders').first().click();
    await page.waitForTimeout(1000);
});

// Canvas: query, then file
const step = async (name) => {
    await type(name.slice(0, 5).toLowerCase());
    hold(300);
    await click(page.locator('.steps button').filter({ hasText: name }).first(), 200, 700);
};
const next = async () => click(page.getByRole('button', { name: /^Add or connect a step after/ }).last(), 160, 400);
const choose = async (label, option) => {
    const select = page.locator('.inspector').getByLabel(label).and(page.locator('select'));
    await moveTo(select, 480);
    clicks.push(now);
    await select.selectOption(await select.locator('option', { hasText: option }).first().getAttribute('value'));
    hold(140);
    await snap(120, 400);
    hold(200);
};
await page.goto(`${BASE_URL}/workflows`);
await page.getByText('ERP order to despatch').first().waitFor();
await snap(0, 1000);
hold(900);
await click(page.locator('.btn.primary', { hasText: 'New workflow' }), 200, 900);
await type('Open orders');
await page.keyboard.press('Enter');
await snap(120);
await next();
hold(500);
await step('Query');
await choose('Connection', 'Demo ERP');
await click(page.locator('.cm-content').first(), 80, 150);
await type("SELECT * FROM orders WHERE status = 'Ready'", 34);
hold(300);
await click(button('Close panel'), 200, 500);
await next();
hold(300);
await step('Destination');
await choose('Destination', 'Demo XML exports');
await choose('Format', 'XML');
await click(button('Close panel'), 200, 500);
await click(button('Save'), 200, 1200);
await clearToasts();
await click(button('Run workflow'), 200, 2000);
hold(1200);
await clearToasts();
await click(page.locator('.svelte-flow__node').filter({ hasText: 'Query' }), 200, 600);
await click(page.getByRole('tab', { name: 'Output' }), 200, 600);
await page.locator('.inspector').getByText('SO-1003').first().waitFor();
hold(1800);

// Inbox: a paused run waits for a person
await click(page.locator('a[href="/inbox"]').first(), 200, 1000);
hold(300);
await click(page.getByText('Approve purchase orders').first(), 200, 900);
hold(1500);
await click(button('Approve'), 200, 1500);
hold(1600);

moves.push({ from: now, to: now + 700, x: moves[0].x, y: moves[0].y });
hold(100);
shots.push({ at: now, fade: 500, png: shots[0].png });
hold(600);

const openStage = async (deviceScaleFactor) => {
    const stage = await browser.newPage({ viewport: { width: 1200, height: 795 }, deviceScaleFactor });
    await stage.setContent(`<!doctype html><style>
* { margin: 0; box-sizing: border-box; }
body { width: 1200px; height: 795px; overflow: hidden; background:
  radial-gradient(120% 130% at 100% 100%, #134e4a 0, #1f655e 18%, #5fa297 45%, #a9d3ca 72%, #e3f2ee 100%); }
#window { position: absolute; left: 90px; top: 69px; width: 1020px; height: 657px; border-radius: 12px; overflow: hidden; background: #fff; }
#shade { position: absolute; left: 90px; top: 69px; width: 1020px; height: 657px; border-radius: 12px; box-shadow: 0 24px 56px -8px #0b3b3859; }
#bar { height: 26px; background: #ebebed; display: flex; align-items: center; gap: 7px; padding-left: 12px; }
#bar i { width: 8px; height: 8px; border-radius: 50%; background: #c3c5c9; }
#screen { position: relative; width: 1020px; height: 631px; }
#screen img { position: absolute; inset: 0; width: 100%; height: 100%; }
#cursor { position: absolute; left: 0; top: 0; width: 24px; height: 24px; transform-origin: 4px 3px; filter: drop-shadow(0 1px 2px #0006); }
#ring { position: absolute; width: 32px; height: 32px; margin: -16px; border-radius: 50%; background: #0f766e; }
#camera { position: absolute; inset: 0; }
</style><div id="camera"><div id="shade"></div><div id="window"><div id="bar"><i></i><i></i><i></i></div>
<div id="screen"><img id="under"><img id="over"><div id="ring"></div>
<svg id="cursor" viewBox="0 0 24 24"><path d="M4 3v16.5l4.3-4 2.7 6.2 3-1.3-2.7-6.1H17z" fill="#0f1f2b" stroke="#fff" stroke-width="1.5" stroke-linejoin="round"/></svg></div></div></div>`);
    await stage.evaluate(
        async (data) => {
            const images = await Promise.all(
                data.shots.map(async ({ png }) => {
                    const image = new Image();
                    image.src = `data:image/png;base64,${png}`;
                    await image.decode();
                    return image.src;
                })
            );
            const $ = (id) => document.getElementById(id);
            const ease = (p) => (p < 0.5 ? 4 * p ** 3 : 1 - (2 - 2 * p) ** 3 / 2);
            const at = (keys, time, props) => {
                const index = keys.findLastIndex((key) => key.from <= time);
                const key = keys[index];
                const previous = keys[index - 1] ?? key;
                const p = key.to > key.from ? ease(Math.min(1, (time - key.from) / (key.to - key.from))) : 1;
                return props.map((prop) => previous[prop] + (key[prop] - previous[prop]) * p);
            };
            const ratio = 1020 / data.width;
            window.render = async (time) => {
                const index = data.shots.findLastIndex((shot) => shot.at <= time);
                const { at: start, fade } = data.shots[index];
                $('under').src = images[Math.max(0, index - 1)];
                $('over').src = images[index];
                $('over').style.opacity = fade ? Math.min(1, (time - start) / fade) : 1;
                const [x, y] = at(data.moves, time, ['x', 'y']);
                const since = time - (data.clicks.findLast((click) => click <= time) ?? -1e9);
                const press = since < 200 ? 1 - 0.14 * Math.sin((Math.PI * since) / 200) : 1;
                $('cursor').style.transform = `translate(${x * ratio - 4}px, ${y * ratio - 3}px) scale(${press})`;
                $('ring').style.cssText =
                    `left:${x * ratio}px;top:${y * ratio}px;opacity:${since < 360 ? 0.28 * (1 - since / 360) : 0};transform:scale(${0.4 + Math.min(1, since / 360) * 0.8})`;
                const [scale, cx, cy] = at(data.zooms, time, ['scale', 'x', 'y']);
                $('camera').style.transformOrigin = `${90 + cx * ratio}px ${95 + cy * ratio}px`;
                $('camera').style.transform = `scale(${scale})`;
                await Promise.all([$('under').decode(), $('over').decode()]);
            };
        },
        { shots, moves, clicks, zooms, width: view.width }
    );
    return stage;
};

const poster = await openStage(2);
await poster.addStyleTag({ content: '#cursor, #ring { display: none; }' });
const { 'screenshot-site': site, ...wide } = stills;
for (const [name, png] of [...Object.entries(wide), ['screenshot-site', site]]) {
    if (name === 'screenshot-site') {
        await poster.setViewportSize({ width: 1200, height: 900 });
        await poster.addStyleTag({ content: 'body { height: 900px } #window, #shade { left: 36px; top: 78px; width: 1128px; height: 744px } #screen { width: 1128px; height: 718px }' });
    }
    await poster.evaluate(async (data) => {
        const over = document.getElementById('over');
        over.src = `data:image/png;base64,${data}`;
        over.style.opacity = 1;
        await over.decode();
    }, png);
    await poster.screenshot({ path: `${WORK}/${name}.png` });
}
await poster.close();

const frames = Math.floor((now / 1000) * fps);
const workers = 4;
await Promise.all(
    Array.from({ length: workers }, async (_, worker) => {
        const stage = await openStage(1);
        for (let frame = worker; frame < frames; frame += workers) {
            await stage.evaluate((time) => window.render(time), (frame * 1000) / fps);
            await stage.screenshot({ path: `${WORK}/frames/${String(frame).padStart(4, '0')}.png` });
        }
    })
);
await browser.close();
console.log(`${frames} frames, ${(now / 1000).toFixed(1)} s`);
