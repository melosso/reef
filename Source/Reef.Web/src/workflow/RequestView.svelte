<script lang="ts">
  import { Copy, Download, Eye } from '@lucide/svelte';
  import { download, request } from '../lib/api';
  import { formatBytes, formatDateTime } from '../lib/format';
  import { copyText, notify } from '../lib/notify';
  import { isAdmin } from '../lib/session.svelte';
  import { tooltip } from '../lib/tooltip';
  import type { TriggerRequestView } from '../models/TriggerRequestView';

  let { runId }: { runId: string } = $props();

  let view = $state<TriggerRequestView | null>(null);
  let revealed = $state(false);
  const url = $derived(`/api/workflow-executions/${runId}/request`);
  const details = $derived(view ? [...Object.entries(view.query), ...Object.entries(view.headers)] : []);
  const notes: Partial<Record<TriggerRequestView['format'], string>> = {
    Empty: 'The request had no body.',
    Binary: 'This file has no text preview.',
    Hidden: 'The body is hidden because it contains hidden fields.',
  };

  async function load(target: string, reveal: boolean) {
    try {
      const loaded = await request<TriggerRequestView>('GET', reveal ? `${target}?reveal=true` : target);
      if (target !== url) return;
      view = loaded;
      revealed = reveal;
    } catch (e) {
      notify.fail(e, 'run-request');
    }
  }

  $effect(() => {
    view = null;
    revealed = false;
    load(url, false);
  });
</script>

{#if view}
  <div>
    {const text = $derived(view.text)}
    <div class="bar">
      <span class="muted" {@attach tooltip(() => formatDateTime(view?.receivedAt))}>
        {view.contentType ?? 'No content type'} · <span class="num">{formatBytes(view.size)}</span>{view.truncated
          ? ' · Start of the body'
          : ''}
      </span>
      {#if isAdmin() && view.hasHidden && !revealed}
        <button
          type="button"
          class="btn ghost"
          {@attach tooltip(() => 'Reef logs who views hidden values')}
          onclick={() => load(url, true)}
        >
          <Eye size={14} />Show hidden values
        </button>
      {/if}
      {#if text}
        <button
          type="button"
          class="btn ghost icon"
          aria-label="Copy body"
          {@attach tooltip(() => 'Copy body')}
          onclick={() => copyText(text)}
        >
          <Copy size={14} />
        </button>
      {/if}
      {#if isAdmin() && view.size > 0}
        <button
          type="button"
          class="btn ghost icon"
          aria-label="Download body"
          {@attach tooltip(() => 'Download body')}
          onclick={() => download(`${url}/body`, 'request-body').catch((e) => notify.fail(e, 'run-request'))}
        >
          <Download size={14} />
        </button>
      {/if}
    </div>
    {#if text}<pre>{text}</pre>{:else}<p class="muted">{notes[view.format]}</p>{/if}
    {#if details.length}
      <details>
        <summary>Headers and query</summary>
        <dl>
          {#each details as [name, value], i (i)}
            <dt>{name}</dt>
            <dd>{value}</dd>
          {/each}
        </dl>
      </details>
    {/if}
  </div>
{/if}

<style>
  .bar {
    display: flex;
    align-items: center;
    gap: 6px;
  }
  .bar .muted {
    margin-right: auto;
  }
  pre {
    margin: 8px 0;
    max-height: 420px;
    overflow: auto;
    padding: 8px 10px;
    border: 1px solid var(--line);
    border-radius: var(--radius);
    font: inherit;
    font-size: 13px;
    white-space: pre-wrap;
    overflow-wrap: anywhere;
  }
  summary {
    color: var(--soft);
    font-size: 13px;
    cursor: pointer;
  }
  dl {
    display: grid;
    grid-template-columns: minmax(100px, max-content) minmax(0, 1fr);
    gap: 4px 16px;
    margin: 8px 0;
    font-size: 13px;
  }
  dt {
    color: var(--soft);
  }
  dd {
    margin: 0;
    overflow-wrap: anywhere;
  }
</style>
