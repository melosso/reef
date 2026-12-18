<script lang="ts">
  import { ChevronDown, ChevronUp } from '@lucide/svelte';
  import StatusMark from '../components/StatusMark.svelte';
  import { formatDateTime, formatNumber, formatRelative } from '../lib/format';
  import { runDuration } from '../lib/runDuration';
  import { statusKind, statusLabel } from '../lib/status';
  import { tooltip } from '../lib/tooltip';
  import type { WorkflowExecution } from '../models/WorkflowExecution';

  let {
    run,
    pinned,
    open = $bindable(),
    titleOf,
    onselect,
    onlatest,
  }: {
    run: WorkflowExecution | null;
    pinned: boolean;
    open: boolean;
    titleOf: (nodeId: string) => string;
    onselect: (nodeId: string) => void;
    onlatest: () => void;
  } = $props();
</script>

<section class="logs" class:open aria-label="Logs">
  <header>
    <button type="button" class="toggle" aria-expanded={open} onclick={() => (open = !open)} use:tooltip={'Logs (L)'}>
      {#if open}<ChevronDown size={14} />{:else}<ChevronUp size={14} />{/if}Logs
    </button>
    {#if run}
      <StatusMark kind={statusKind(run.status)} label={statusLabel(run.status)} />
      <span class="muted" use:tooltip={formatDateTime(run.startedAt)}>
        {pinned ? 'Run from' : 'Last run'}
        {formatRelative(run.startedAt)}
      </span>
      {#if run.completedAt}<span class="muted num">{runDuration(run)}</span>{/if}
      {#if pinned}<button type="button" class="btn ghost" onclick={onlatest}>Latest run</button>{/if}
    {/if}
  </header>
  {#if open}
    {#if run?.nodes.length}
      <ol>
        {#each run.nodes as step (step.id)}
          <li>
            <button type="button" onclick={() => onselect(step.nodeId)}>
              <StatusMark kind={statusKind(step.status)} />
              <span class="name">
                {titleOf(step.nodeId)}{#if step.iteration > 0}<span class="muted"> pass {step.iteration + 1}</span>{/if}
              </span>
              <span class="num muted">{formatNumber(step.rowCount)} {step.rowCount === 1 ? 'row' : 'rows'}</span>
              <span class="num muted">{runDuration(step)}</span>
              <span class="message" class:err={step.status === 'Failed'}>{step.errorMessage?.split('\n')[0] ?? ''}</span>
            </button>
          </li>
        {/each}
      </ol>
    {:else}
      <p class="none">Run the workflow to see each step here.</p>
    {/if}
  {/if}
</section>

<style>
  .logs {
    display: flex;
    flex-direction: column;
    min-height: 0;
    background: var(--surface);
    border-top: 1px solid var(--line-strong);
  }
  .logs.open {
    height: 240px;
  }
  header {
    display: flex;
    align-items: center;
    gap: 12px;
    height: 36px;
    flex: none;
    padding: 0 8px;
    font-size: 13px;
  }
  .toggle {
    display: inline-flex;
    align-items: center;
    gap: 6px;
    padding: 4px 8px;
    border: 0;
    border-radius: var(--radius);
    background: none;
    color: var(--ink);
    font: inherit;
    font-weight: 600;
    cursor: pointer;
  }
  .toggle:hover {
    background: var(--hover);
  }
  ol {
    flex: 1;
    overflow: auto;
    margin: 0;
    padding: 0 0 8px;
    list-style: none;
  }
  li button {
    display: grid;
    grid-template-columns: 16px minmax(120px, 240px) 80px 64px minmax(0, 1fr);
    align-items: center;
    gap: 12px;
    width: 100%;
    padding: 6px 16px;
    border: 0;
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
  .name,
  .message {
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }
  .message {
    color: var(--muted);
  }
  .message.err {
    color: var(--err);
  }
  .none {
    margin: 0;
    padding: 8px 16px;
    color: var(--muted);
    font-size: 13px;
  }
</style>
