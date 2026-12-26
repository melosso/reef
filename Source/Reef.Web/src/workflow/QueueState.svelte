<script lang="ts">
  import StatusMark from '../components/StatusMark.svelte';
  import { api } from '../lib/api';
  import { formatNumber } from '../lib/format';
  import { tooltip } from '../lib/tooltip';
  import type { QueueStatus } from '../models/QueueStatus';

  let { workflowId, nodeId }: { workflowId: string; nodeId: string } = $props();

  let status = $state<QueueStatus | null>(null);

  const LABELS: Record<QueueStatus['state'], string> = {
    Off: 'Not listening',
    Connecting: 'Connecting',
    Listening: 'Listening',
    Retrying: 'Cannot connect',
  };
  const KINDS = { Off: 'off', Connecting: 'run', Listening: 'ok', Retrying: 'err' } as const;

  $effect(() => {
    const url = `/api/workflows/${workflowId}/queues/${nodeId}/status`;
    let current = true;
    const load = () =>
      api
        .get<QueueStatus>(url)
        .then((loaded) => {
          if (current) status = loaded;
        })
        .catch(() => {
          if (current) status = null;
        });
    load();
    const timer = setInterval(load, 5000);
    return () => {
      current = false;
      clearInterval(timer);
    };
  });
</script>

{#if status}
  <div class="field" role="status">
    <span {@attach tooltip(() => (status?.state === 'Off' ? 'Save and activate the workflow to start listening' : null))}>
      <StatusMark kind={KINDS[status.state]} label={LABELS[status.state]} />
      {#if status.waiting}<span class="muted">· {formatNumber(status.waiting)} waiting</span>{/if}
      {#if status.failed}<span class="muted">·</span>
        <a href="/executions?workflow={workflowId}&status=Failed">{formatNumber(status.failed)} failed</a>{/if}
    </span>
    {#if status.error}<p class="error">{status.error}</p>{/if}
  </div>
{/if}

<style>
  .error {
    margin: 4px 0 0;
    color: var(--err);
    font-size: 13px;
    overflow-wrap: anywhere;
  }
  a {
    color: var(--err);
  }
</style>
