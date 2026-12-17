<script lang="ts">
  import { CircleCheck, Unplug } from '@lucide/svelte';
  import { checkNow, connection } from '../lib/connectivity.svelte';

  let checking = $state(false);

  async function retry() {
    checking = true;
    await checkNow();
    checking = false;
  }
</script>

<div class="bar" class:restored={connection.state === 'restored'} class:hidden={connection.state === 'online'} role="status" aria-live="polite">
  {#if connection.state === 'offline'}
    <Unplug size={14} aria-hidden="true" />
    <span>Reef API unreachable. Retrying every 5 seconds. Unsaved changes stay in this tab.</span>
    <button type="button" onclick={retry} disabled={checking}>{checking ? 'Checking' : 'Retry now'}</button>
  {:else if connection.state === 'restored'}
    <CircleCheck size={14} aria-hidden="true" />
    <span>Back online</span>
  {/if}
</div>

<style>
  .bar {
    display: flex;
    align-items: center;
    gap: 8px;
    min-height: 28px;
    padding: 4px 12px;
    flex-shrink: 0;
    font-size: 12px;
    color: var(--ink);
    background: color-mix(in srgb, var(--warn) 14%, var(--surface));
    border-bottom: 1px solid color-mix(in srgb, var(--warn) 40%, var(--surface));
  }
  .bar :global(svg) {
    color: var(--warn);
    flex-shrink: 0;
  }
  .restored {
    background: var(--accent-soft);
    border-bottom-color: color-mix(in srgb, var(--ok) 40%, var(--surface));
  }
  .restored :global(svg) {
    color: var(--ok);
  }
  .hidden {
    min-height: 0;
    padding: 0;
    border: 0;
  }
  button {
    margin-left: auto;
    padding: 0;
    border: 0;
    background: none;
    font: inherit;
    font-weight: 500;
    color: var(--ink);
    text-decoration: underline;
    text-underline-offset: 2px;
    cursor: pointer;
  }
  button:disabled {
    color: var(--muted);
    cursor: default;
  }
</style>
