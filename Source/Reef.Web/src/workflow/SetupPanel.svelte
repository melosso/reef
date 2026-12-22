<script lang="ts">
  import { X } from '@lucide/svelte';
  import PanelGrip from '../components/PanelGrip.svelte';
  import StatusMark from '../components/StatusMark.svelte';
  import { stepIcon } from '../editor/icons';
  import type { FieldError } from '../lib/api';
  import type { SetupStep } from '../models/SetupStep';

  let {
    steps,
    general,
    checked,
    onopen,
    onclose,
    onresize,
  }: {
    steps: SetupStep[];
    general: FieldError[];
    checked: boolean;
    onopen: (step: SetupStep) => void;
    onclose: () => void;
    onresize: (width: number | null) => void;
  } = $props();

  let completed = $state(false);
  const ready = $derived(checked && !general.length && steps.every((s) => !s.issues.length));
  const shown = $derived(checked ? steps.filter((s) => completed || s.issues.length) : []);
  // Messages start with the step name, the list shows that already
  const short = (step: SetupStep, message: string) =>
    message.startsWith(`${step.name}: `) ? message.slice(step.name.length + 2) : message;
</script>

<aside class="setup" aria-label="Setup">
  <PanelGrip {onresize} />
  <div class="head">
    <h2>Setup</h2>
    <button type="button" class="btn ghost icon" aria-label="Close panel" onclick={onclose}><X size={15} /></button>
  </div>
  <div class="body" aria-live="polite">
    {#each general as issue (issue.message)}<p class="general"><StatusMark kind="err" />{issue.message}</p>{/each}
    {#if shown.length}
      <ul>
        {#each shown as step (step.id)}
          {const Icon = $derived(stepIcon(step.icon))}
          <li>
            <button type="button" onclick={() => onopen(step)}>
              <Icon size={15} />
              <span class="text">
                <strong>{step.name}</strong>
                {#each step.issues as issue (`${issue.field}:${issue.message}`)}<span class="issue">
                    {short(step, issue.message)}
                  </span>{/each}
              </span>
              <StatusMark kind={step.issues.length ? 'err' : 'ok'} />
            </button>
          </li>
        {/each}
      </ul>
    {/if}
    {#if ready}<p class="ready">Setup complete</p>{:else if !checked}<p class="ready">Checking</p>{/if}
  </div>
  <label class="check foot"><input type="checkbox" role="switch" bind:checked={completed} />Show completed steps</label>
</aside>

<style>
  .setup {
    position: absolute;
    top: 0;
    right: 0;
    bottom: 0;
    width: var(--inspector);
    display: flex;
    flex-direction: column;
    background: var(--surface);
    border-left: 1px solid var(--line-strong);
    box-shadow: -8px 0 24px var(--shadow);
    z-index: 5;
  }
  .head {
    display: flex;
    align-items: center;
    padding: 16px 20px 12px;
  }
  .head h2 {
    flex: 1;
  }
  .body {
    flex: 1;
    overflow: auto;
    padding: 0 20px 20px;
  }
  .general {
    display: flex;
    align-items: baseline;
    gap: 8px;
    margin: 0 0 12px;
  }
  ul {
    display: grid;
    gap: 8px;
    margin: 0;
    padding: 0;
    list-style: none;
  }
  li button {
    display: flex;
    align-items: flex-start;
    gap: 10px;
    width: 100%;
    padding: 10px 12px;
    border: 1px solid var(--line-strong);
    border-radius: var(--radius);
    background: none;
    color: var(--ink);
    font: inherit;
    text-align: left;
    cursor: pointer;
  }
  li button:hover {
    background: var(--hover);
  }
  .text {
    flex: 1;
    min-width: 0;
    display: grid;
    gap: 4px;
    overflow-wrap: anywhere;
  }
  strong {
    font-weight: 500;
  }
  .issue {
    color: var(--soft);
  }
  .ready {
    margin: 20px 0;
    color: var(--muted);
    text-align: center;
  }
  .foot {
    padding: 12px 20px;
    border-top: 1px solid var(--line);
  }
</style>
