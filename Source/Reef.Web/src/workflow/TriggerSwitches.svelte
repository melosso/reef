<script lang="ts">
  import { tooltip } from '../lib/tooltip';
  import type { Workflow } from '../models/Workflow';
  import { stepTitle } from './graph';

  let {
    workflow,
    label,
    onchange,
  }: { workflow: Workflow; label: (type: string) => string; onchange: (id: string, disabled: boolean) => void } = $props();

  const triggers = $derived(workflow.nodes.filter((n) => n.type === 'schedule' || n.type === 'webhook'));
</script>

{#each triggers as node (node.id)}
  <label
    class="check"
    {@attach tooltip(() =>
      node.type === 'webhook'
        ? 'Off rejects calls to this webhook, the URL stays the same'
        : 'Off stops this schedule, other triggers keep working',
    )}
  >
    <span>{stepTitle(workflow, node, label(node.type))}</span>
    <input type="checkbox" role="switch" checked={!node.disabled} onchange={(e) => onchange(node.id, !e.currentTarget.checked)} />
  </label>
{/each}

<style>
  .check {
    justify-content: space-between;
  }
  span {
    min-width: 0;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }
</style>
