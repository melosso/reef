<script lang="ts">
  import type { Snippet } from 'svelte';

  let { title, children }: { title: string; children: Snippet } = $props();
</script>

<svelte:head><title>{title}</title></svelte:head>

<div class="wrap">
  <main class="card">
    {@render children()}
  </main>
</div>

<style>
  .wrap {
    min-height: 100%;
    display: flex;
    justify-content: center;
    align-items: flex-start;
    padding: 16vh 24px 24px;
    background-color: var(--bg);
    background-image: radial-gradient(var(--dot) 1px, transparent 1px);
    background-size: 20px 20px;
  }
  .card {
    width: 400px;
    max-width: 100%;
    padding: 32px;
    background: var(--surface);
    border: 1px solid var(--line);
    border-radius: var(--radius);
    display: flex;
    flex-direction: column;
    gap: 20px;
  }
  .card :global(h1) {
    font-size: 22px;
    font-weight: 600;
    letter-spacing: -0.01em;
  }
  .card :global(input:not([type='checkbox'])) {
    font-size: 14px;
    padding: 10px 12px;
  }
  .card :global(.btn.full) {
    width: 100%;
    justify-content: center;
    min-height: 40px;
    font-size: 14px;
  }
  .card :global(.back) {
    display: inline-flex;
    align-items: center;
    gap: 4px;
    align-self: flex-start;
    font-size: 14px;
    color: var(--accent-ink);
    text-decoration: none;
  }
  .card :global(.back:hover) {
    text-decoration: underline;
  }
</style>
