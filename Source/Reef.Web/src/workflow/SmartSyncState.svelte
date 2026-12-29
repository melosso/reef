<script lang="ts">
  import { Ellipsis, ListChecks, RotateCcw } from '@lucide/svelte';
  import ContextMenu from '../components/ContextMenu.svelte';
  import Pager from '../components/Pager.svelte';
  import { api, download } from '../lib/api';
  import { confirm } from '../lib/confirm.svelte';
  import { formatDateTime, formatNumber, formatRelative } from '../lib/format';
  import { notify } from '../lib/notify';
  import { tooltip } from '../lib/tooltip';
  import type { PagedResult } from '../models/PagedResult';
  import type { SyncedRow } from '../models/SyncedRow';
  import type { SyncPreview } from '../models/SyncPreview';
  import type { SyncState } from '../models/SyncState';
  import type { SyncStateFile } from '../models/SyncStateFile';
  import type { SyncStateFilter } from '../models/SyncStateFilter';

  let { workflowId, nodeId, refresh }: { workflowId: string; nodeId: string; refresh: unknown } = $props();

  let synced = $state<SyncState | null>(null);
  let bulk = $state<'ids' | 'dates' | null>(null);
  let list = $state<PagedResult<SyncedRow> | null>(null);
  let selected = $state<string[]>([]);
  let search = $state('');
  let page = $state(1);
  let pageSize = $state(10);
  let reload = $state(0);
  let ids = $state('');
  let from = $state('');
  let to = $state('');
  let busy = $state(false);
  let checking = $state(false);
  let mode: 'merge' | 'replace' = 'merge';
  let transfer = $state<'export' | 'import' | null>(null);
  let picker = $state<HTMLInputElement>();
  let menu: ContextMenu;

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

  $effect(() => {
    void refresh;
    void reload;
    const query = `${url}/rows?page=${page}&pageSize=${pageSize}&search=${encodeURIComponent(search.trim())}`;
    let stale = false;
    const timer = setTimeout(
      () =>
        api
          .get<PagedResult<SyncedRow>>(query)
          .then((loaded) => {
            if (stale) return;
            list = loaded;
            if (page > loaded.totalPages) page = loaded.totalPages;
          })
          .catch((e) => {
            if (!stale) notify.fail(e, 'sync-rows');
          }),
      150,
    );
    return () => {
      stale = true;
      clearTimeout(timer);
    };
  });

  // Several key columns are stored as one list
  function label(id: string) {
    if (!id.startsWith('["')) return id;
    try {
      return (JSON.parse(id) as string[]).join(', ');
    } catch {
      return id;
    }
  }

  function toggle(id: string) {
    selected = selected.includes(id) ? selected.filter((s) => s !== id) : [...selected, id];
  }

  function pick(how: 'merge' | 'replace') {
    mode = how;
    picker?.click();
  }

  function openMenu(e: MouseEvent & { currentTarget: HTMLElement }) {
    const at = e.currentTarget.getBoundingClientRect();
    const none = !synced?.rows;
    menu.show({ x: at.right - 220, y: at.bottom + 4 }, [
      [{ label: 'Export', disabled: none || !!transfer, run: save }],
      [
        { label: 'Import and merge', disabled: !!transfer, run: () => pick('merge') },
        { label: 'Import and replace', disabled: !!transfer, run: () => pick('replace') },
      ],
      [
        { label: 'Reset by id list', disabled: none, run: () => (bulk = 'ids') },
        { label: 'Reset by first sync date', disabled: none, run: () => (bulk = 'dates') },
        { label: 'Reset all rows', disabled: none, danger: true, run: () => reset({ scope: 'all' }) },
      ],
    ]);
  }

  async function preview() {
    checking = true;
    try {
      const found = await api.post<SyncPreview>(`${url}/preview`, {});
      const counts = `${formatNumber(found.new)} new, ${formatNumber(found.changed)} changed, ${formatNumber(found.unchanged)} unchanged, ${found.deleted ? `${formatNumber(found.deleted)} deleted` : `${formatNumber(found.notMatched)} not matched`}`;
      notify.info(counts, { key: 'sync-preview' });
    } catch (e) {
      notify.fail(e, 'sync-preview');
    } finally {
      checking = false;
    }
  }

  async function save() {
    transfer = 'export';
    try {
      await download(`${url}/export`, 'smart-sync.json');
    } catch (e) {
      notify.fail(e, 'sync-export');
    } finally {
      transfer = null;
    }
  }

  async function restore(file: File | undefined) {
    if (!file) return;
    const target = url;
    transfer = 'import';
    try {
      const content = await file
        .text()
        .then((text) => JSON.parse(text) as SyncStateFile | null)
        .catch(() => null);
      if (!content) {
        notify.error('This is not a Smart Sync file', { key: 'sync-import' });
        return;
      }
      const merge = mode === 'merge';
      const sure = await confirm({
        title: `Import ${plural(content.rows?.length ?? 0)}?`,
        message: merge
          ? 'Reef adds the rows from the file. If a row exists in both, Reef keeps the most recent one.'
          : 'Reef replaces the synced rows of this step with the rows from the file. You cannot undo this.',
        confirm: merge ? 'Merge' : 'Replace',
        danger: !merge,
      });
      if (!sure) return;
      const saved = await api.post<SyncState>(`${target}/import?mode=${mode}`, content);
      notify.success(`${plural(saved.rows)} imported`, { key: 'sync-import' });
      const next = await api.get<SyncState>(target);
      if (target === url) {
        synced = next;
        selected = [];
        reload++;
      }
    } catch (e) {
      notify.fail(e, 'sync-import');
    } finally {
      transfer = null;
      if (picker) picker.value = '';
    }
  }

  const bulkFilter = (): SyncStateFilter =>
    bulk === 'ids' ? { scope: 'ids', ids: ids.split('\n') } : { scope: 'dates', from: iso(from), to: iso(to) };

  async function reset(filter: SyncStateFilter) {
    const target = url;
    busy = true;
    try {
      const { rows } = await api.post<SyncState>(`${target}/match`, filter);
      if (!rows) {
        notify.info('No synced rows match', { key: 'sync-reset' });
        return;
      }
      const sure = await confirm({
        title: `Reset ${plural(rows)}?`,
        message: 'The next run will treat these rows as new, so later steps may send or write them again. This cannot be undone.',
        confirm: 'Reset',
        danger: true,
      });
      if (!sure) return;
      const removed = await api.post<SyncState>(`${target}/reset`, filter);
      notify.success(`${plural(removed.rows)} reset`, { key: 'sync-reset' });
      const next = await api.get<SyncState>(target);
      if (target !== url) return;
      synced = next;
      selected = [];
      bulk = null;
      reload++;
    } catch (e) {
      notify.fail(e, 'sync-reset');
    } finally {
      busy = false;
    }
  }
</script>

<ContextMenu bind:this={menu} label="Synced rows" />
{#if synced}
  <div class="field" role="group" aria-labelledby="sync-title">
    <div class="head">
      <span
        class="title"
        id="sync-title"
        {@attach tooltip(() => (synced?.lastSeenAt ? `Last synced ${formatDateTime(synced.lastSeenAt)}` : null))}
      >
        Synced rows <span class="count">{formatNumber(synced.rows)}</span>
      </span>
      <button
        type="button"
        class="btn ghost icon"
        aria-label="Check rows"
        aria-busy={checking}
        disabled={checking}
        onclick={preview}
        {@attach tooltip(() => 'Count new and changed rows. Nothing is sent or saved.')}
      >
        <ListChecks size={15} />
      </button>
      <button
        type="button"
        class="btn ghost icon"
        aria-label="More actions for synced rows"
        aria-haspopup="menu"
        aria-busy={!!transfer}
        onclick={openMenu}
      >
        <Ellipsis size={15} />
      </button>
      <input
        bind:this={picker}
        type="file"
        accept=".json,application/json"
        hidden
        aria-label="Smart Sync file"
        onchange={(e) => restore(e.currentTarget.files?.[0])}
      />
    </div>
    {#if bulk}
      {#if bulk === 'ids'}
        <textarea aria-label="Ids" rows="4" placeholder="One id per line" spellcheck="false" bind:value={ids}></textarea>
      {:else}
        <div class="line">
          <label>From<input type="datetime-local" bind:value={from} /></label>
          <label>To<input type="datetime-local" bind:value={to} /></label>
        </div>
      {/if}
      <div class="line">
        <button type="button" class="btn danger" aria-busy={busy} disabled={busy} onclick={() => reset(bulkFilter())}>
          <RotateCcw size={14} />Reset rows
        </button>
        <button type="button" class="btn" onclick={() => (bulk = null)}>Cancel</button>
      </div>
    {:else if synced.rows}
      <input
        type="search"
        aria-label="Search synced rows by id"
        placeholder="Search by id"
        bind:value={search}
        oninput={() => (page = 1)}
      />
      {#if list}
        <ul>
          {#each list.data as row (row.id)}
            <li>
              <label>
                <input type="checkbox" checked={selected.includes(row.id)} onchange={() => toggle(row.id)} />
                <span class="id" {@attach tooltip(() => (label(row.id).length > 28 ? label(row.id) : null))}>{label(row.id)}</span>
                <span class="when" {@attach tooltip(() => `First synced ${formatDateTime(row.firstSeenAt)}`)}>
                  {formatRelative(row.lastSeenAt)}
                </span>
              </label>
            </li>
          {:else}
            <li class="none">No synced rows match</li>
          {/each}
        </ul>
        {#if list.totalCount > 10}
          <Pager bind:page bind:pageSize total={list.totalCount} pages={list.totalPages} compact sizes={[10, 25, 50, 100]} />
        {/if}
      {/if}
      {#if selected.length}
        <div class="line">
          <button type="button" class="btn danger" aria-busy={busy} disabled={busy} onclick={() => reset({ scope: 'ids', ids: selected })}>
            <RotateCcw size={14} />Reset {plural(selected.length)}
          </button>
          <button type="button" class="btn" onclick={() => (selected = [])}>Clear</button>
        </div>
      {/if}
    {/if}
  </div>
{/if}

<style>
  .field {
    gap: 8px;
  }
  .head {
    display: flex;
    align-items: center;
    gap: 4px;
  }
  .title {
    margin-right: auto;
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
  ul {
    margin: 0;
    padding: 0;
    border: 1px solid var(--line);
    border-radius: var(--radius);
    list-style: none;
  }
  li + li {
    border-top: 1px solid var(--line);
  }
  li label {
    display: flex;
    align-items: center;
    gap: 8px;
    margin: 0;
    padding: 7px 10px;
    font-size: 13px;
    font-weight: 400;
    cursor: pointer;
  }
  li label:hover {
    background: var(--hover);
  }
  .id {
    flex: 1;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
    color: var(--ink);
    font-variant-numeric: tabular-nums;
  }
  .when,
  .none {
    color: var(--muted);
    font-size: 12px;
  }
  .none {
    padding: 10px;
  }
</style>
