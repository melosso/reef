<script lang="ts">
  import { connection } from '../lib/connectivity.svelte';

  let { what, onretry }: { what: string; onretry: () => void } = $props();

  $effect(() => {
    if (connection.state === 'restored') onretry();
  });
</script>

<div class="retry">
  <span>Could not load {what}</span>
  <button type="button" class="btn" onclick={onretry}>Try again</button>
</div>

<style>
  .retry {
    display: flex;
    align-items: center;
    justify-content: center;
    gap: 12px;
  }
</style>
