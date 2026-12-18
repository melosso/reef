<script lang="ts">
  import StatusMark from '../components/StatusMark.svelte';
  import { api } from '../lib/api';
  import { formatDateTime, formatRelative } from '../lib/format';
  import { runDuration } from '../lib/runDuration';
  import { statusKind, statusLabel } from '../lib/status';
  import { tooltip } from '../lib/tooltip';
  import type { WorkflowExecution } from '../models/WorkflowExecution';

  let {
    workflowId,
    current,
    onpick,
    ondebug,
  }: { workflowId: string; current: string | null; onpick: (id: string) => void; ondebug: () => void } = $props();

  let runs = $state<WorkflowExecution[] | null>(null);

  $effect(() => {
    const id = workflowId;
    const load = () =>
      api
        .get<WorkflowExecution[]>(`/api/workflows/${id}/executions`)
        .then((list) => (runs = list))
        .catch(() => (runs ??= []));
    load();
    const timer = setInterval(load, 10000);
    return () => clearInterval(timer);
  });
</script>

<aside class="runs" aria-label="Runs of this workflow">
  <header>
    <h2>Runs</h2>
    {#if current}<button type="button" class="btn" onclick={ondebug} use:tooltip={'Open this run on the editor canvas'}>
        Debug in editor
      </button>{/if}
  </header>
  <ul>
    {#each runs ?? [] as r (r.id)}
      <li>
        <button type="button" aria-current={r.id === current ? 'true' : undefined} onclick={() => onpick(r.id)}>
          <StatusMark kind={statusKind(r.status)} label={statusLabel(r.status)} />
          <span class="when" use:tooltip={formatDateTime(r.startedAt)}>{formatRelative(r.startedAt)}</span>
          <span class="num muted">{runDuration(r)}</span>
        </button>
      </li>
    {:else}
      {#if runs}<li class="none">No runs yet.</li>{/if}
    {/each}
  </ul>
</aside>

<style>
  .runs {
    display: flex;
    flex-direction: column;
    width: 280px;
    min-height: 0;
    background: var(--surface);
    border-right: 1px solid var(--line-strong);
  }
  header {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
    padding: 12px 16px;
    border-bottom: 1px solid var(--line);
  }
  h2 {
    margin: 0;
    font-size: 14px;
    font-weight: 600;
  }
  ul {
    flex: 1;
    overflow: auto;
    margin: 0;
    padding: 0;
    list-style: none;
  }
  li button {
    display: grid;
    grid-template-columns: 1fr auto auto;
    align-items: center;
    gap: 12px;
    width: 100%;
    padding: 10px 16px;
    border: 0;
    border-bottom: 1px solid var(--line);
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
  .when {
    color: var(--soft);
  }
  .none {
    padding: 12px 16px;
    color: var(--muted);
    font-size: 13px;
  }
</style>
