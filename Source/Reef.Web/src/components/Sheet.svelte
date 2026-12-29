<script lang="ts">
  import type { Snippet } from 'svelte';
  import { X } from '@lucide/svelte';

  let {
    title,
    onclose,
    children,
    footer,
    wide = false,
  }: {
    title: string;
    onclose: () => void;
    children: Snippet;
    footer?: Snippet;
    wide?: boolean;
  } = $props();

  let sheet: HTMLElement;

  $effect(() => {
    const opener = document.activeElement;
    const inerted: HTMLElement[] = [];
    for (let node: HTMLElement = sheet; node.parentElement && node !== document.body; node = node.parentElement) {
      for (const sibling of node.parentElement.children) {
        if (!(sibling instanceof HTMLElement) || sibling === node || sibling.inert) continue;
        if (sibling.matches('dialog, :has(dialog), [aria-live], .sheet-scrim, script, style')) continue;
        sibling.inert = true;
        inerted.push(sibling);
      }
    }
    (sheet.querySelector<HTMLElement>('.sheet-body :is(input, select, textarea)') ?? sheet).focus({ preventScroll: true });
    return () => {
      inerted.forEach((el) => (el.inert = false));
      if (opener instanceof HTMLElement) opener.focus({ preventScroll: true });
    };
  });

  function onkeydown(e: KeyboardEvent) {
    if (e.key !== 'Escape' || document.querySelector('dialog[open]')) return;
    // Escape would also close the dialog that asks about unsaved changes
    e.preventDefault();
    onclose();
  }
</script>

<svelte:window {onkeydown} />

<div class="sheet-scrim" aria-hidden="true"></div>
<aside bind:this={sheet} tabindex="-1" class={['sheet', { wide }]} aria-label={title}>
  <div class="sheet-head">
    <h2>{title}</h2>
    <button type="button" class="btn ghost icon" aria-label="Close panel" onclick={onclose}><X size={16} /></button>
  </div>
  <div class="sheet-body">{@render children()}</div>
  {#if footer}<div class="sheet-foot">{@render footer()}</div>{/if}
</aside>

<style>
  .sheet:focus {
    outline: none;
  }
  .wide {
    width: min(760px, 100vw);
  }
</style>
