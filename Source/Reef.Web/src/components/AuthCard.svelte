<script lang="ts">
  import type { Snippet } from 'svelte';
  import StrokeBackground from './StrokeBackground.svelte';
  import Logo from './Logo.svelte';

  let { title, children }: { title: string; children: Snippet } = $props();
</script>

<svelte:head><title>{title}</title></svelte:head>

<div class="wrap">
  <StrokeBackground />
  <main>
    <header>
      <Logo size={38} />
      <h1>{title}</h1>
    </header>
    {@render children()}
  </main>
</div>

<style>
  .wrap {
    min-height: 100%;
    display: flex;
    justify-content: center;
    align-items: center;
    padding: 32px 24px 9vh;
    background-color: var(--bg);
    position: relative;
    isolation: isolate;
    overflow: clip;
  }
  main {
    position: relative;
    width: 332px;
    max-width: 100%;
    display: flex;
    flex-direction: column;
    gap: 20px;
  }
  main::before {
    content: '';
    position: absolute;
    inset: -130px -160px;
    z-index: -1;
    pointer-events: none;
    background: radial-gradient(ellipse, var(--bg) 49%, transparent 72%);
  }
  header {
    display: grid;
    justify-items: center;
    gap: 14px;
    margin-bottom: 6px;
  }
  h1 {
    margin: 0;
    font-size: 24px;
    font-weight: 550;
    letter-spacing: -0.035em;
  }
  main :global(input:not([type='checkbox'])) {
    padding: 10px 12px;
  }
  main :global(.btn.full) {
    width: 100%;
    justify-content: center;
    min-height: 40px;
    font-size: 14px;
  }
  main :global(.back) {
    display: inline-flex;
    align-items: center;
    gap: 4px;
    align-self: center;
    font-size: 13px;
    color: var(--accent-ink);
    text-decoration: none;
  }
  main :global(.back:hover) {
    text-decoration: underline;
  }
</style>
