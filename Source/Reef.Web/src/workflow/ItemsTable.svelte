<script lang="ts">
  import { Copy, Ungroup } from '@lucide/svelte';
  import SampleFiles from './SampleFiles.svelte';
  import ValueTree from './ValueTree.svelte';
  import { startMapping } from '../lib/mapping';
  import { isEmpty, isSimple, valueText } from '../lib/valueText';
  import { arrowTabs } from '../lib/arrowTabs';
  import { copyText } from '../lib/notify';
  import { tooltip } from '../lib/tooltip';
  import type { ItemsSample } from '../models/ItemsSample';

  let {
    outputs,
    empty,
    action = '',
    fileMode = 'count',
    mappable = false,
    onsplit,
  }: {
    outputs: Record<string, ItemsSample>;
    empty: string;
    action?: string;
    fileMode?: 'count' | 'list' | 'hidden';
    mappable?: boolean;
    onsplit?: (column: string, port: string) => void;
  } = $props();

  const groups = $derived(outputs.main?.groups);
  const shown = $derived(groups ? { ...groups, ...(outputs.error && { error: outputs.error }) } : outputs);
  const ports = $derived(Object.keys(shown));
  const first = $derived((groups && ports.find((p) => shown[p].total)) ?? ports[0] ?? null);
  let picked = $state<string | null>(null);
  const port = $derived(picked && ports.includes(picked) ? picked : first);
  const sample = $derived(port ? shown[port] : null);
  const columns = $derived(
    sample ? (sample.columns.length ? sample.columns.map((c) => c.name) : [...new Set(sample.items.flatMap((i) => Object.keys(i)))]) : [],
  );
  const json = $derived(sample ? JSON.stringify(sample.items, null, 2) : '');
  let asJson = $state(false);
  const lists = $derived(onsplit && sample ? columns.filter((c) => sample.items.some((i) => Array.isArray(i[c]) && i[c].length)) : []);
</script>

{#if !sample}
  <p class="muted">{empty}</p>
{:else}
  {#if ports.length > 1}
    <div class="ports" role="tablist" aria-label="Outputs" {@attach arrowTabs}>
      {#each ports as p (p)}
        <button type="button" role="tab" aria-selected={p === port} onclick={() => (picked = p)}>
          {p} <span class="num">{shown[p].total}</span>
        </button>
      {/each}
    </div>
  {/if}
  <div class="bar">
    <p class="muted">
      {#if !sample.total && sample.files.length && fileMode === 'list'}
        {sample.files.length} {sample.files.length === 1 ? 'file' : 'files'}
      {:else}
        {#if sample.total > sample.items.length}First <span class="num">{sample.items.length}</span> of&nbsp;{/if}<span class="num">
          {sample.total}
        </span>
        {sample.total === 1 ? 'row' : 'rows'}{action && !groups ? ` ${action}` : ''}{#if sample.files.length && fileMode === 'count'}, <span
            class="num"
          >
            {sample.files.length}
          </span>
          {sample.files.length === 1 ? 'file' : 'files'}{/if}
      {/if}
    </p>
    {#if sample.items.length}
      <div class="views">
        <button type="button" aria-pressed={!asJson} onclick={() => (asJson = false)}>Table</button>
        <button type="button" aria-pressed={asJson} onclick={() => (asJson = true)}>JSON</button>
        <button type="button" aria-label="Copy JSON" {@attach tooltip(() => 'Copy JSON')} onclick={() => copyText(json)}>
          <Copy size={14} />
        </button>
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
            {#each columns as c (c)}
              <th draggable={mappable} ondragstart={(e) => startMapping(e, [c])}>
                {c}
                {#if lists.includes(c)}
                  <button
                    type="button"
                    aria-label="Split {c} into rows"
                    {@attach tooltip(() => 'Split into rows')}
                    onclick={() => onsplit?.(c, groups && port !== 'error' ? 'main' : port!)}
                  >
                    <Ungroup size={14} />
                  </button>
                {/if}
              </th>
            {/each}
          </tr>
        </thead>
        <tbody>
          {#each sample.items as row, i (i)}
            <tr>
              {#each columns as c (c)}
                {#if isSimple(row[c])}
                  <td class={{ blank: isEmpty(row[c]) }}>{valueText(row[c])}</td>
                {:else}
                  <td class="nested"><ValueTree value={row[c] as object} path={[c]} {mappable} /></td>
                {/if}
              {/each}
            </tr>
          {/each}
        </tbody>
      </table>
    </div>
  {/if}
  {#if sample.files.length && fileMode !== 'hidden'}
    <SampleFiles files={sample.files} />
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
  .data td {
    max-width: 220px;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
    vertical-align: top;
  }
  .data td.nested {
    max-width: 420px;
    white-space: normal;
    overflow-wrap: anywhere;
  }
  .data td.blank {
    color: var(--muted);
    font-style: italic;
  }
  .data th[draggable='true'] {
    cursor: grab;
  }
</style>
