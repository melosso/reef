<script lang="ts">
  import { untrack } from 'svelte';
  import { api } from '../lib/api';
  import { formatMoment, formatRelative } from '../lib/format';
  import { runOutcome } from '../lib/runOutcome';
  import { statusKind } from '../lib/status';
  import { tooltip } from '../lib/tooltip';
  import type { WorkflowExecution } from '../models/WorkflowExecution';

  let {
    workflowId,
    current,
    reload,
    onpick,
  }: { workflowId: string; current: string | null; reload: number; onpick: (id: string | null) => void } = $props();

  const FILTERS = ['All', 'Failed', 'Waiting', 'Success'];
  let runs = $state<WorkflowExecution[] | null>(null);
  let live = $state(true);
  let filter = $state('All');
  const shown = $derived((runs ?? []).filter((r) => filter === 'All' || r.status === filter));

  $effect(() => {
    const id = workflowId;
    void reload;
    const load = () =>
      api
        .get<WorkflowExecution[]>(`/api/workflows/${id}/executions`)
        .then((list) => {
          runs = list;
          untrack(() => current && !list.some((r) => r.id === current) && onpick(list[0]?.id ?? null));
        })
        .catch(() => (runs ??= []));
    load();
    if (!live) return;
    const timer = setInterval(load, 5000);
    return () => clearInterval(timer);
  });
</script>

<aside class="runs" aria-label="Runs of this workflow">
  <header>
    <label class="live"><input type="checkbox" bind:checked={live} /> Auto refresh</label>
    <select bind:value={filter} aria-label="Filter runs by status">
      {#each FILTERS as f (f)}<option value={f}>{f === 'All' ? 'All runs' : f}</option>{/each}
    </select>
  </header>
  <ul>
    {#each shown as r (r.id)}
      <li class={statusKind(r.status)}>
        <button type="button" aria-current={r.id === current ? 'true' : undefined} onclick={() => onpick(r.id)}>
          <span class="when" use:tooltip={formatRelative(r.startedAt)}>{formatMoment(r.startedAt)}</span>
          <span class="what">{runOutcome(r)}</span>
        </button>
      </li>
    {:else}
      {#if runs}<li class="none">{filter === 'All' ? 'No runs yet' : `No ${filter.toLowerCase()} runs`}</li>{/if}
    {/each}
  </ul>
</aside>

<style>
  .runs {
    display: flex;
    flex-direction: column;
    width: 280px;
    height: 100%;
    min-height: 0;
    background: var(--surface);
    border-right: 1px solid var(--line-strong);
  }
  header {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
    padding: 10px 12px;
    border-bottom: 1px solid var(--line);
    font-size: 13px;
  }
  .live {
    display: inline-flex;
    align-items: center;
    gap: 6px;
  }
  .live {
    white-space: nowrap;
  }
  select {
    width: auto;
    font: inherit;
  }
  ul {
    flex: 1;
    overflow: auto;
    margin: 0;
    padding: 4px 0;
    list-style: none;
  }
  li {
    --bar: var(--line-strong);
  }
  li.ok {
    --bar: var(--ok);
  }
  li.err {
    --bar: var(--err);
  }
  li.warn {
    --bar: var(--warn);
  }
  li.run {
    --bar: var(--accent);
  }
  li button {
    display: flex;
    flex-direction: column;
    gap: 2px;
    width: 100%;
    padding: 8px 12px;
    border: 0;
    border-left: 3px solid var(--bar);
    background: none;
    color: var(--ink);
    font: inherit;
    font-size: 13px;
    text-align: left;
    cursor: pointer;
  }
  li button:hover {
    background: var(--hover);
  }
  li button[aria-current='true'] {
    background: color-mix(in srgb, var(--ink) 8%, transparent);
  }
  .what {
    color: var(--soft);
    font-size: 12px;
  }
  .err .what {
    color: var(--err);
  }
  .none {
    padding: 12px 16px;
    color: var(--muted);
    font-size: 13px;
  }
</style>
