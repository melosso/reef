<script lang="ts">
  import { ListChecks, RotateCcw } from '@lucide/svelte';
  import { api } from '../lib/api';
  import { confirm } from '../lib/confirm.svelte';
  import { formatDateTime, formatNumber } from '../lib/format';
  import { notify } from '../lib/notify';
  import { tooltip } from '../lib/tooltip';
  import type { SyncPreview } from '../models/SyncPreview';
  import type { SyncState } from '../models/SyncState';
  import type { SyncStateFilter } from '../models/SyncStateFilter';

  let { workflowId, nodeId, refresh }: { workflowId: string; nodeId: string; refresh: unknown } = $props();

  let synced = $state<SyncState | null>(null);
  let scope = $state<SyncStateFilter['scope']>('all');
  let ids = $state('');
  let from = $state('');
  let to = $state('');
  let busy = $state(false);
  let checking = $state(false);

  const url = $derived(`/api/workflows/${workflowId}/nodes/${nodeId}/sync-state`);
  const plural = (n: number) => `${formatNumber(n)} ${n === 1 ? 'row' : 'rows'}`;
  const iso = (value: string) => (value ? new Date(value).toISOString() : null);

  $effect(() => {
    void refresh;
    const current = url;
    api
      .get<SyncState>(current)
      .then((loaded) => {
        if (current === url) synced = loaded;
      })
      .catch(() => {
        if (current === url) synced = null;
      });
  });

  async function preview() {
    checking = true;
    try {
      const found = await api.post<SyncPreview>(`${url}/preview`, {});
      const counts = `${formatNumber(found.new)} new, ${formatNumber(found.changed)} changed, ${formatNumber(found.unchanged)} unchanged`;
      notify.info(counts, { key: 'sync-preview' });
    } catch (e) {
      notify.fail(e, 'sync-preview');
    } finally {
      checking = false;
    }
  }

  async function reset() {
    const target = url;
    const filter: SyncStateFilter = { scope };
    if (scope === 'ids') filter.ids = ids.split('\n');
    if (scope === 'dates') Object.assign(filter, { from: iso(from), to: iso(to) });
    busy = true;
    try {
      const { rows } = await api.post<SyncState>(`${target}/match`, filter);
      if (!rows) {
        notify.info('No synced rows match', { key: 'sync-reset' });
        return;
      }
      const sure = await confirm({
        title: `Reset ${plural(rows)}?`,
        message:
          'The next run treats them as new, so later steps send or write them again. This applies to this step only and cannot be undone.',
        confirm: 'Reset',
        danger: true,
      });
      if (!sure) return;
      const removed = await api.post<SyncState>(`${target}/reset`, filter);
      notify.success(`${plural(removed.rows)} reset`, { key: 'sync-reset' });
      const next = await api.get<SyncState>(target);
      if (target === url) synced = next;
    } catch (e) {
      notify.fail(e, 'sync-reset');
    } finally {
      busy = false;
    }
  }
</script>

{#if synced}
  <div class="field" role="group" aria-labelledby="sync-title">
    <span
      class="title"
      id="sync-title"
      {@attach tooltip(() => (synced?.lastSeenAt ? `Last synced ${formatDateTime(synced.lastSeenAt)}` : null))}
    >
      Synced rows <span class="count">{formatNumber(synced.rows)}</span>
    </span>
    <button
      type="button"
      class="btn check"
      aria-busy={checking}
      disabled={checking}
      onclick={preview}
      {@attach tooltip(() => 'Counts the rows of the saved workflow. Sends and saves nothing')}
    >
      <ListChecks size={14} />Check rows
    </button>
    <div class="line">
      <select aria-label="Rows to reset" bind:value={scope} disabled={!synced.rows}>
        <option value="all">All rows of this step</option>
        <option value="ids">Rows by id</option>
        <option value="dates">Rows by first sync date</option>
      </select>
      <button type="button" class="btn danger" disabled={!synced.rows} aria-busy={busy} onclick={reset}>
        <RotateCcw size={14} />Reset
      </button>
    </div>
    {#if scope === 'ids'}
      <textarea aria-label="Ids" rows="4" placeholder="One id per line" spellcheck="false" bind:value={ids}></textarea>
    {:else if scope === 'dates'}
      <div class="line">
        <label>From<input type="datetime-local" bind:value={from} /></label>
        <label>To<input type="datetime-local" bind:value={to} /></label>
      </div>
    {/if}
  </div>
{/if}

<style>
  .field {
    gap: 8px;
  }
  .title {
    align-self: flex-start;
    font-size: 13px;
    font-weight: 500;
    color: var(--soft);
  }
  .count {
    color: var(--ink);
    font-variant-numeric: tabular-nums;
  }
  .line {
    display: flex;
    gap: 8px;
  }
  .line label {
    flex: 1;
    min-width: 0;
    margin: 0;
  }
  .btn {
    flex: none;
  }
  .check {
    align-self: flex-start;
  }
</style>
