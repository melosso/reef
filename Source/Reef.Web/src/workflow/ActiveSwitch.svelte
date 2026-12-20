<script lang="ts">
  import { notify } from '../lib/notify';
  import { tooltip } from '../lib/tooltip';
  import { setWorkflowActive, triggerHint } from '../lib/workflows';
  import type { Workflow } from '../models/Workflow';

  let {
    workflow,
    disabled = false,
    busy = $bindable(false),
    onchange,
    onsaved,
  }: {
    workflow: Workflow;
    disabled?: boolean;
    busy?: boolean;
    onchange: (active: boolean) => void;
    onsaved: (active: boolean, version: number) => void;
  } = $props();

  async function toggle(active: boolean) {
    onchange(active);
    if (!workflow.id) return;
    busy = true;
    try {
      const { version } = await setWorkflowActive(workflow, active);
      onsaved(active, version);
    } catch (e) {
      onchange(!active);
      notify.fail(e, 'workflow-active');
    } finally {
      busy = false;
    }
  }
</script>

<label class={['check', { off: !workflow.active }]} {@attach tooltip(() => triggerHint(workflow))}>
  <input
    type="checkbox"
    role="switch"
    aria-label="Active"
    checked={workflow.active}
    disabled={disabled || busy}
    onchange={(e) => toggle(e.currentTarget.checked)}
  />
  <span>{workflow.active ? 'Active' : 'Inactive'}</span>
</label>

<style>
  .check {
    font-size: 13px;
  }
  .off {
    color: var(--muted);
  }
  span {
    min-width: 52px;
  }
</style>
