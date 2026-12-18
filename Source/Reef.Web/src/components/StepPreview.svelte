<script lang="ts">
  import { formatDateTime, formatNumber, formatRelative } from '../lib/format';
  import { tooltip } from '../lib/tooltip';
  import type { WorkflowHoldPreview } from '../models/WorkflowHoldPreview';
  import ItemsTable from '../workflow/ItemsTable.svelte';

  let { preview, busy, ondecide }: { preview: WorkflowHoldPreview; busy: boolean; ondecide: (approve: boolean) => void } = $props();

  const hold = $derived(preview.hold);
</script>

<article class="preview">
  <header>
    <h2>{hold.stepName}</h2>
    {#if hold.status === 'Pending'}
      <div class="actions">
        <button type="button" class="btn danger" disabled={busy} onclick={() => ondecide(false)}>Reject</button>
        <button type="button" class="btn primary" disabled={busy} onclick={() => ondecide(true)}>Approve</button>
      </div>
    {/if}
  </header>
  <dl class="meta">
    <dt>Workflow</dt>
    <dd><a href="/workflows/{hold.workflowId}">{hold.workflowName ?? 'Deleted workflow'}</a></dd>
    <dt>Run</dt>
    <dd>
      <a href="/executions/{hold.workflowExecutionId}">
        Paused <span use:tooltip={formatDateTime(hold.createdAt)}>{formatRelative(hold.createdAt)}</span>
      </a>
    </dd>
    <dt>Rows</dt>
    <dd class="num">{formatNumber(hold.rowCount)}</dd>
    {#if hold.decidedBy}
      <dt>{hold.status}</dt>
      <dd>by {hold.decidedBy} <span use:tooltip={formatDateTime(hold.decidedAt)}>{formatRelative(hold.decidedAt)}</span></dd>
    {/if}
  </dl>
  {#if preview.sample}
    <div class="rows"><ItemsTable outputs={{ rows: preview.sample }} empty="No rows" /></div>
  {/if}
</article>

<style>
  .preview {
    display: flex;
    flex-direction: column;
    gap: 16px;
    height: 100%;
    min-height: 0;
    padding: 24px 32px;
  }
  header {
    display: flex;
    flex-wrap: wrap;
    align-items: flex-start;
    gap: 12px 16px;
  }
  h2 {
    flex: 1 1 280px;
    min-width: 0;
    font-size: 18px;
    font-weight: 600;
    word-break: break-word;
  }
  .actions {
    display: flex;
    gap: 8px;
    flex: none;
  }
  .meta {
    display: grid;
    grid-template-columns: 72px minmax(0, 1fr);
    gap: 6px 12px;
    margin: 0;
  }
  dt {
    color: var(--muted);
  }
  dd {
    margin: 0;
  }
  .rows {
    flex: 1;
    min-height: 0;
    overflow: auto;
  }
</style>
