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

<div class="bar" class:hidden={connection.state === 'online' || dismissed} role="status" aria-live="polite">
  {#if !dismissed && connection.state === 'offline'}
    <strong class="offline">Offline</strong>
    <span>Reef API unreachable. Retrying every 5 seconds. Unsaved changes stay in this tab.</span>
    <button type="button" class="retry" onclick={retry} disabled={checking}>{checking ? 'Checking' : 'Retry now'}</button>
  {:else if !dismissed && connection.state === 'restored'}
    <strong class="online">Online</strong>
    <span>Connection restored.</span>
  {/if}
  {#if !dismissed && connection.state !== 'online'}
    <button type="button" class="close" onclick={() => (dismissed = true)} aria-label="Dismiss" use:tooltip={'Dismiss'}>
      <svg viewBox="0 0 12 12" width="12" height="12" aria-hidden="true">
        <path d="M2.5 2.5l7 7M9.5 2.5l-7 7" />
      </svg>
    </button>
  {/if}
</div>

<style>
  .bar {
    display: flex;
    align-items: center;
    gap: 8px;
    min-height: 32px;
    padding: 0 8px 0 16px;
    flex-shrink: 0;
    font-size: 13px;
    color: var(--soft);
    background: var(--surface);
    border-bottom: 1px solid var(--line);
  }
  .hidden {
    min-height: 0;
    padding: 0;
    border: 0;
  }
  strong {
    font-weight: 600;
  }
  .offline {
    color: var(--warn);
  }
  .online {
    color: var(--ok);
  }
  button {
    padding: 0;
    border: 0;
    background: none;
    font: inherit;
    cursor: pointer;
  }
  .retry {
    margin-left: auto;
    font-weight: 500;
    color: var(--accent-ink);
  }
  .retry:hover {
    text-decoration: underline;
    text-underline-offset: 2px;
  }
  .retry:disabled {
    color: var(--muted);
    cursor: default;
    text-decoration: none;
  }
  .close {
    display: grid;
    place-items: center;
    width: 24px;
    height: 24px;
    border-radius: var(--radius);
    color: var(--muted);
  }
  .online ~ .close {
    margin-left: auto;
  }
  .close:hover {
    color: var(--ink);
    background: var(--hover);
  }
  .close path {
    fill: none;
    stroke: currentColor;
    stroke-width: 1.5;
    stroke-linecap: round;
  }
</style>
