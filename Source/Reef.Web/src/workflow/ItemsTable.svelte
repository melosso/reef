<script lang="ts">
  import { Copy } from '@lucide/svelte';
  import { formatBytes } from '../lib/format';
  import { arrowTabs } from '../lib/arrowTabs';
  import { copyText } from '../lib/notify';
  import { tooltip } from '../lib/tooltip';
  import type { ItemsSample } from '../models/ItemsSample';

  let { outputs, empty }: { outputs: Record<string, ItemsSample>; empty: string } = $props();

  const ports = $derived(Object.keys(outputs));
  let picked = $state<string | null>(null);
  const port = $derived(picked && ports.includes(picked) ? picked : (ports[0] ?? null));
  const sample = $derived(port ? outputs[port] : null);
  const columns = $derived(
    sample ? (sample.columns.length ? sample.columns.map((c) => c.name) : [...new Set(sample.items.flatMap((i) => Object.keys(i)))]) : [],
  );
  const json = $derived(sample ? JSON.stringify(sample.items, null, 2) : '');
  let asJson = $state(false);

  function cell(value: unknown): string {
    if (value === null || value === undefined) return '';
    if (Array.isArray(value)) return `[${value.length}]`;
    if (typeof value !== 'object') return String(value);
    const values = Object.values(value);
    return values.every((v) => v === null || typeof v !== 'object') ? values.join(' ') : `{${Object.keys(value).join(', ')}}`;
  }
</script>

{#if !sample}
  <p class="muted">{empty}</p>
{:else}
  {#if ports.length > 1}
    <div class="ports" role="tablist" aria-label="Outputs" use:arrowTabs>
      {#each ports as p (p)}
        <button type="button" role="tab" aria-selected={p === port} onclick={() => (picked = p)}>
          {p} <span class="num">{outputs[p].total}</span>
        </button>
      {/each}
    </div>
  {/if}
  <div class="bar">
    <p class="muted">
      {#if sample.total > sample.items.length}First <span class="num">{sample.items.length}</span> of
      {/if}<span class="num">{sample.total}</span>
      {sample.total === 1 ? 'row' : 'rows'}{#if sample.files.length}, <span class="num">{sample.files.length}</span>
        {sample.files.length === 1 ? 'file' : 'files'}{/if}
    </p>
    {#if sample.items.length}
      <div class="views">
        <button type="button" aria-pressed={!asJson} onclick={() => (asJson = false)}>Table</button>
        <button type="button" aria-pressed={asJson} onclick={() => (asJson = true)}>JSON</button>
        <button type="button" aria-label="Copy JSON" use:tooltip={'Copy JSON'} onclick={() => copyText(json)}><Copy size={14} /></button>
      </div>
    {/if}
  </div>
  {#if sample.items.length && asJson}
    <pre class="table-wrap">{json}</pre>
  {:else if sample.items.length}
    <div class="table-wrap">
      <table class="data">
        <thead>
          <tr>
            {#each columns as c (c)}<th>{c}</th>{/each}
          </tr>
        </thead>
        <tbody>
          {#each sample.items as row, i (i)}
            <tr>
              {#each columns as c (c)}<td title={typeof row[c] === 'object' && row[c] !== null ? JSON.stringify(row[c]) : undefined}>
                  {cell(row[c])}
                </td>{/each}
            </tr>
          {/each}
        </tbody>
      </table>
    </div>
  {/if}
  {#if sample.files.length}
    <ul class="files">
      {#each sample.files as f (f.path)}
        <li><span>{f.name}</span><span class="num muted">{formatBytes(f.size)}</span></li>
      {/each}
    </ul>
  {/if}
{/if}

<style>
  .ports {
    display: flex;
    gap: 4px;
    flex-wrap: wrap;
    margin-bottom: 8px;
  }
  .ports button {
    padding: 4px 8px;
    border: 1px solid var(--line-strong);
    border-radius: var(--radius);
    background: var(--surface);
    color: var(--soft);
    font: inherit;
    font-size: 13px;
    cursor: pointer;
  }
  .ports button[aria-selected='true'] {
    border-color: var(--accent);
    color: var(--ink);
  }
  .bar {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
  }
  .views {
    display: flex;
  }
  .views button {
    display: inline-flex;
    align-items: center;
    padding: 2px 8px;
    border: 0;
    background: none;
    color: var(--soft);
    font: inherit;
    font-size: 13px;
    cursor: pointer;
  }
  .views button[aria-pressed='true'] {
    color: var(--ink);
    text-decoration: underline;
    text-underline-offset: 4px;
  }
  pre {
    max-height: 480px;
    margin: 8px 0 0;
    font: inherit;
    font-size: 13px;
    white-space: pre;
  }
  .table-wrap {
    max-width: 100%;
    overflow: auto;
    margin-top: 8px;
  }
  td {
    max-width: 220px;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }
  .files {
    list-style: none;
    margin: 8px 0 0;
    padding: 0;
  }
  .files li {
    display: flex;
    justify-content: space-between;
    gap: 12px;
    padding: 6px 0;
    border-bottom: 1px solid var(--line);
  }
</style>
