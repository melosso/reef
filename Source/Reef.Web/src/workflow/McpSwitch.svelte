<script lang="ts">
  import { mcpSettings } from '../lib/mcpSettings.svelte';
  import { tooltip } from '../lib/tooltip';

  let { workflowId }: { workflowId: string } = $props();

  const settings = mcpSettings();
  $effect(() => {
    settings.load();
  });
</script>

{#if settings.current?.enabled}
  <label class="check" {@attach tooltip(() => 'MCP clients can read and run this workflow, and see the rows of its runs')}>
    Available in MCP<input
      type="checkbox"
      role="switch"
      disabled={settings.busy}
      checked={settings.current.workflows[workflowId] ?? settings.current.shareNewWorkflows}
      onchange={(e) =>
        settings.toggle(e.currentTarget, { workflows: { ...settings.current?.workflows, [workflowId]: e.currentTarget.checked } })}
    />
  </label>
{/if}

<style>
  label {
    justify-content: space-between;
  }
</style>
