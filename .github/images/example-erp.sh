#!/usr/bin/env bash
# Renders example-erp.webp from the demo, start it on fresh data with
#   dotnet run .contrib/SeedWorkflows.cs && dotnet run .contrib/SeedWorkflows.cs -- --serve
# Usage: .github/images/example-erp.sh [url]
set -euo pipefail

url="${1:-http://127.0.0.1:8085}"
out="$(cd "$(dirname "$0")" && pwd)/example-erp.webp"
curl -fsS -o /dev/null "$url/health" || { echo "No demo at $url" >&2; exit 1; }

tools="$(mktemp -d)"
trap 'rm -rf "$tools"' EXIT
npm install --silent --no-audit --no-fund --prefix "$tools" playwright-core
"$tools/node_modules/.bin/playwright-core" install chromium

NODE_PATH="$tools/node_modules" node - "$url" "$out" <<'JS'
const { chromium } = require('playwright-core');
const { writeFileSync } = require('node:fs');
const [url, out] = process.argv.slice(2);

const icon = (path, size = 16) => `<svg viewBox="0 0 16 16" width="${size}" height="${size}"><path d="${path}"/></svg>`;
const frame = (image) => `<!doctype html><style>
  body { margin: 0; height: 100vh; display: grid; place-items: center; font: 13px Inter, Cantarell, sans-serif; color: #3d3d40;
    background: radial-gradient(120% 130% at 100% 100%, #134e4a 0, #1f655e 18%, #5fa297 45%, #a9d3ca 72%, #e3f2ee 100%); }
  .window { width: 1440px; border-radius: 12px; overflow: hidden; box-shadow: 0 0 0 1px #0f3d3a40, 0 30px 70px #0b3b3859; }
  .bar { height: 46px; padding: 0 12px; display: grid; grid-template-columns: 1fr 460px 1fr; align-items: center; background: #ebebed; border-bottom: 1px solid #d5d6d9; }
  .side { display: flex; gap: 14px; align-items: center; }
  .side:last-child { justify-content: end; }
  .url { height: 30px; border-radius: 8px; background: #dcdcdf; display: flex; gap: 7px; align-items: center; justify-content: center; }
  .button { width: 24px; height: 24px; border-radius: 50%; background: #dadade; display: grid; place-items: center; }
  svg { fill: none; stroke: currentColor; stroke-width: 1.6; stroke-linecap: round; stroke-linejoin: round; }
  .button svg { stroke-width: 2.5; }
  img { display: block; width: 100%; }
</style>
<div class="window">
  <div class="bar">
    <div class="side">${icon('M10 3 5 8l5 5')}${icon('m6 3 5 5-5 5')}${icon('M13 8a5 5 0 1 1-1.5-3.6M13 2v3h-3')}</div>
    <div class="url">${icon('M3 7h10v7H3zM5 7V5a3 3 0 0 1 6 0v2', 13)}reef.example.com</div>
    <div class="side">${['M3 11h10', 'M3 3h10v10H3z', 'm3 3 10 10M13 3 3 13'].map((p) => `<span class="button">${icon(p, 10)}</span>`).join('')}</div>
  </div>
  <img src="data:image/png;base64,${image}">
</div>`;

(async () => {
  const browser = await chromium.launch();
  try {
    const app = await browser.newPage({ viewport: { width: 1440, height: 520 }, deviceScaleFactor: 2, colorScheme: 'light' });
    const login = await app.request.post(`${url}/api/auth/login`, { data: { username: 'admin@reef.local', password: 'reef-dev-password' } });
    if (!login.ok()) throw new Error(`Sign in failed with ${login.status()}`);
    const { token } = await login.json();
    await app.addInitScript((t) => {
      localStorage.setItem('reef_token', t);
      localStorage.setItem('reef_username', 'admin@reef.local');
      localStorage.setItem('reef_role', 'Admin');
    }, token);
    const workflows = await (await app.request.get(`${url}/api/workflows`, { headers: { Authorization: `Bearer ${token}` } })).json();
    const workflow = workflows.find((w) => w.name === 'ERP order to despatch');
    if (!workflow) throw new Error('The demo has no ERP order to despatch workflow');
    await app.goto(`${url}/workflows/${workflow.id}`);
    await app.getByText('Succeeded in').first().waitFor();
    await app.waitForTimeout(1000);
    const image = (await app.screenshot()).toString('base64');

    const page = await browser.newPage({ viewport: { width: 1640, height: 840 }, deviceScaleFactor: 2 });
    await page.setContent(frame(image));
    const devtools = await page.context().newCDPSession(page);
    const { data } = await devtools.send('Page.captureScreenshot', {
      format: 'webp',
      quality: 88,
      clip: { x: 0, y: 0, width: 1640, height: 840, scale: 2 },
    });
    writeFileSync(out, Buffer.from(data, 'base64'));
    console.log(`Saved ${out}`);
  } finally {
    await browser.close();
  }
})().catch((e) => {
  console.error(e.message);
  process.exit(1);
});
JS
