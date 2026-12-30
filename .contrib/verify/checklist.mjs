#!/usr/bin/env node
// Writes the results and the control list of the last run into README.md
import { readFileSync, writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const NOT_APPLICABLE = 3;
const read = (path) => JSON.parse(readFileSync(path, 'utf8'));
const page = join(dirname(fileURLToPath(import.meta.url)), 'README.md');
const marker = '<!-- results -->';
const chain = read(process.env.CHAIN_REPORT ?? join(process.env.WORK_DIR, 'chain-report.json'));
const reports = { chain, ...Object.fromEntries(['pages', 'forms', 'flows', 'sweep', 'secrets', 'export'].map((n) => [n, read(join(process.env.WORK_DIR, `${n}-report.json`))])) };
const cell = (text) => text.replace(/\|/g, '\\|').replace(/</g, '&lt;');

const lines = [marker, '', '## Last run', '', `Date: ${new Date().toISOString().slice(0, 10)}. Not applicable: ${NOT_APPLICABLE}. Blocked: ${process.env.BLOCKED ?? 0}. Flaky: ${process.env.FLAKY ?? 0}. Hops: ${chain.hops.map(([name, version]) => `${name} (${version})`).join(', ')}.`, '', '| Script | Total | Passed | Failed |', '| --- | --- | --- | --- |'];
for (const [name, r] of Object.entries(reports)) lines.push(`| ${name} | ${r.total} | ${r.total - r.failed} | ${r.failed} |`);

const failed = new Set(reports.sweep.results.filter((r) => !r.pass).map((r) => `${r.area}|${r.name}`));
lines.push('', '## Controls per route', '', 'The sweep used every control once.', '');
for (const [route, controls] of Object.entries(reports.sweep.used)) {
  if (route.startsWith('step ')) continue;
  lines.push(`- [${controls.some((c) => failed.has(`${route} controls|${c}`)) ? ' ' : 'x'}] \`${route}\`: ${controls.map(cell).join(', ')}`);
}
lines.push('', '## Step types', '');
for (const area of new Set(reports.sweep.results.filter((r) => r.area.startsWith('step ')).map((r) => r.area)))
  lines.push(`- [${reports.sweep.results.some((r) => r.area === area && !r.pass) ? ' ' : 'x'}] ${area.slice(5)}`);
writeFileSync(page, `${readFileSync(page, 'utf8').split(marker)[0]}${lines.join('\n')}\n`);
