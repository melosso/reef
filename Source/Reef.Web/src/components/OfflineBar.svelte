<script lang="ts">
  import { checkNow, connection } from '../lib/connectivity.svelte';
  import { tooltip } from '../lib/tooltip';

  let checking = $state(false);
  let dismissed = $state(false);

  $effect(() => {
    if (connection.state === 'online') dismissed = false;
  });

  async function retry() {
    checking = true;
    await checkNow();
    checking = false;
  }
</script>

<div
  class={['bar', { restored: connection.state === 'restored', hidden: connection.state === 'online' || dismissed }]}
  role="status"
  aria-live="polite"
>
  {#if !dismissed && connection.state !== 'online'}
    {#if connection.state === 'offline'}
      <span>Unable to reach backend</span>
      <button type="button" class="retry" onclick={retry} disabled={checking}>{checking ? 'Checking' : 'Retry?'}</button>
    {:else}
      <span>Back online</span>
    {/if}
    <button type="button" class="close" onclick={() => (dismissed = true)} aria-label="Dismiss" {@attach tooltip(() => 'Dismiss')}>
      <svg viewBox="0 0 12 12" width="12" height="12" aria-hidden="true">
        <path d="M2.5 2.5l7 7M9.5 2.5l-7 7" />
      </svg>
    </button>
  {/if}
</div>

<style>
  .bar {
    position: relative;
    display: flex;
    align-items: center;
    justify-content: center;
    gap: 8px;
    min-height: 32px;
    padding: 0 40px;
    flex-shrink: 0;
    font-size: 13px;
    font-weight: 500;
    color: var(--ink);
    background: color-mix(in srgb, var(--warn) 24%, var(--surface));
  }
  .hidden {
    min-height: 0;
    padding: 0;
  }
  .bar:not(.hidden) {
    z-index: 41;
  }
  .bar:not(.hidden) + :global(.view .sheet) {
    top: 32px;
  }
  .restored {
    background: color-mix(in srgb, var(--ok) 20%, var(--surface));
  }
  button {
    padding: 0;
    border: 0;
    background: none;
    font: inherit;
    color: inherit;
    cursor: pointer;
  }
  .retry {
    margin-left: 4px;
    font-weight: 500;
    text-decoration: underline;
    text-decoration-color: color-mix(in srgb, currentColor 40%, transparent);
    text-underline-offset: 3px;
  }
  .retry:hover {
    text-decoration-color: currentColor;
  }
  .retry:disabled {
    opacity: 0.6;
    cursor: default;
  }
  .close {
    position: absolute;
    right: 6px;
    display: grid;
    place-items: center;
    width: 22px;
    height: 22px;
    border-radius: var(--radius);
    opacity: 0.7;
  }
  .close:hover {
    opacity: 1;
    background: color-mix(in srgb, currentColor 15%, transparent);
  }
  .close path {
    fill: none;
    stroke: currentColor;
    stroke-width: 1.5;
    stroke-linecap: round;
  }
</style>
