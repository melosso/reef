<script lang="ts">
  import { Copy } from '@lucide/svelte';
  import { formatNumber } from '../lib/format';
  import { copyText } from '../lib/notify';
  import { tooltip } from '../lib/tooltip';
  import type { ItemsSample } from '../models/ItemsSample';
  import ItemsTable from './ItemsTable.svelte';
  import SampleFiles from './SampleFiles.svelte';

  let { outputs, type, final }: { outputs: Record<string, ItemsSample>; type: string; final: boolean } = $props();

  const main = $derived(outputs.main);
  const node = $derived(main?.nodeType ?? type);
  const activity = $derived(main?.activity);
  const fileAction = $derived(
    node === 'template' ? 'Rendered' : node === 'destination' ? 'Delivered' : node === 'fetch' && !main?.total ? 'Fetched' : '',
  );
  const actions: Record<string, string> = {
    query: 'read',
    parse: 'parsed',
    mapping: 'mapped',
    merge: 'merged',
    deltasync: 'changed',
    fetch: 'received',
    splitout: 'split out',
  };
  const action = $derived(node === 'split' && main?.splitColumn ? `grouped by ${main.splitColumn}` : actions[node]);

  function count(n: number, unit: string) {
    return `${formatNumber(n)} ${unit}${n === 1 ? '' : 's'}`;
  }
</script>

{#if activity?.kind === 'failed'}
  <p>{outputs.error ? 'The rows went to the error output' : 'The step failed and the rows went on'}</p>
{:else if main && fileAction}
  {const files = $derived(activity?.kind === 'rendered' && !activity.count ? [] : main.files)}
  <div class="summary">
    {#if final && main.total && files.length}
      {fileAction} · {count(main.total, 'row')}, {count(files.length, 'file')}
    {:else}
      {fileAction} {count(files.length, 'file')}
    {/if}
  </div>
  {#if files.length}
    <SampleFiles {files} />
  {/if}
  {#if activity?.preview != null}
    {const preview = $derived(activity.preview)}
    <div class="preview">
      <span>{files.length > 1 ? 'First file preview' : 'Preview'}{activity.truncated ? ' (truncated)' : ''}</span>
      <button
        type="button"
        class="btn ghost"
        aria-label="Copy preview"
        {@attach tooltip(() => 'Copy preview')}
        onclick={() => copyText(preview)}
      >
        <Copy size={14} />
      </button>
    </div>
    <pre>{preview}</pre>
  {/if}
{:else if main && node === 'email'}
  <p>{activity?.kind === 'sent' ? `Sent ${count(activity.count, 'email')}` : 'Email step completed'}</p>
{:else if main && node === 'publish'}
  <p>{activity?.kind === 'sent' ? `Sent ${count(activity.count, 'message')}` : 'Messages sent'}</p>
{:else if main && node === 'write'}
  <p>{activity?.kind === 'written' ? `Wrote ${count(activity.count, 'row')}` : 'Write completed'}</p>
{:else if main && node === 'command'}
  <p>{activity?.kind === 'affected' ? `${count(activity.count, 'row')} affected` : 'Command completed'}</p>
{:else if main && !main.total && !main.files.length && ['manual', 'schedule', 'webhook', 'queue'].includes(node)}
  <p>
    {node === 'manual'
      ? 'Started manually'
      : node === 'schedule'
        ? 'Started on schedule'
        : node === 'queue'
          ? 'Message received'
          : 'Webhook received'}
  </p>
{:else}
  <ItemsTable
    {outputs}
    empty="No output"
    action={final && main?.files.length ? '' : action}
    fileMode={final ? 'count' : node === 'fetch' || !main?.total ? 'list' : 'hidden'}
  />
{/if}

<style>
  .summary,
  .preview {
    color: var(--soft);
    margin: 8px 0 0;
  }
  .preview {
    display: flex;
    align-items: center;
    gap: 6px;
  }
  pre {
    margin: 4px 0;
    font: inherit;
    white-space: pre-wrap;
    overflow-wrap: anywhere;
  }
</style>
