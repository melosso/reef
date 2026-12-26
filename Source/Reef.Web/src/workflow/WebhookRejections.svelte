<script lang="ts">
  import { api } from '../lib/api';
  import { formatDateTime, formatRelative } from '../lib/format';
  import { tooltip } from '../lib/tooltip';
  import type { WebhookRejection } from '../models/WebhookRejection';

  let { workflowId, nodeId, refresh }: { workflowId: string; nodeId: string; refresh: unknown } = $props();

  let refused = $state<WebhookRejection[]>([]);

  $effect(() => {
    void refresh;
    api
      .get<WebhookRejection[]>(`/api/workflows/${workflowId}/webhooks/${nodeId}/rejections`)
      .then((list) => (refused = list))
      .catch(() => (refused = []));
  });
</script>

{#if refused.length}
  <details class="field">
    <summary {@attach tooltip(() => 'Requests that did not start a run since Reef started')}>Refused requests ({refused.length})</summary>
    <ul>
      {#each refused as item, i (i)}
        <li>
          <span class="muted" {@attach tooltip(() => formatDateTime(item.at))}>{formatRelative(item.at)}</span>
          {item.reason}
        </li>
      {/each}
    </ul>
  </details>
{/if}

<style>
  summary {
    font-size: 13px;
    font-weight: 500;
    color: var(--soft);
    cursor: pointer;
  }
  ul {
    margin: 0;
    padding: 0;
    list-style: none;
    font-size: 13px;
  }
  li {
    padding: 6px 0;
    border-bottom: 1px solid var(--line);
    overflow-wrap: anywhere;
  }
</style>
