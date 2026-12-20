<script lang="ts">
  import { tick } from 'svelte';
  import type { MenuItem } from '../models/MenuItem';

  let { label }: { label: string } = $props();

  let menu: HTMLElement;
  let groups = $state<MenuItem[][]>([]);
  let left = $state(0);
  let top = $state(0);
  let back: HTMLElement | null = null;

  export async function show(at: { x: number; y: number }, items: MenuItem[][]) {
    if (!groups.length) back = document.activeElement as HTMLElement | null;
    groups = items.filter((g) => g.length);
    menu.showPopover?.();
    await tick();
    left = Math.max(8, Math.min(at.x, innerWidth - menu.offsetWidth - 8));
    top = Math.max(8, Math.min(at.y, innerHeight - menu.offsetHeight - 8));
    menu.focus({ preventScroll: true });
  }

  function hide(refocus = false) {
    if (!groups.length) return;
    groups = [];
    menu.hidePopover?.();
    if (refocus) back?.focus({ preventScroll: true });
  }

  function pick(item: MenuItem) {
    hide(true);
    item.run();
  }

  function onkeydown(e: KeyboardEvent) {
    e.stopPropagation();
    if (e.key === 'Escape' || e.key === 'Tab') {
      e.preventDefault();
      hide(true);
      return;
    }
    const step = { ArrowDown: 1, ArrowUp: -1, Home: 0, End: 0 }[e.key];
    if (step === undefined) return;
    e.preventDefault();
    const buttons = [...menu.querySelectorAll<HTMLButtonElement>('button:not(:disabled)')];
    const now = buttons.indexOf(document.activeElement as HTMLButtonElement);
    const next = e.key === 'Home' ? 0 : e.key === 'End' ? -1 : now < 0 && step < 0 ? -1 : (now + step) % buttons.length;
    buttons.at(next)?.focus();
  }

  const outside = (e: Event) => !menu.contains(e.target as Node) && hide();
</script>

<svelte:window onpointerdowncapture={outside} onwheelcapture={outside} onblur={() => hide()} onresize={() => hide()} />

<div
  bind:this={menu}
  popover="manual"
  class="menu"
  role="menu"
  tabindex="-1"
  aria-label={label}
  style:left="{left}px"
  style:top="{top}px"
  {onkeydown}
  oncontextmenu={(e) => e.preventDefault()}
>
  {#each groups as group, i (i)}
    {#if i}<div class="line" role="separator"></div>{/if}
    {#each group as item (item.label)}
      <button
        type="button"
        role="menuitem"
        tabindex="-1"
        class={{ danger: item.danger }}
        disabled={item.disabled}
        onpointerenter={(e) => e.currentTarget.focus({ preventScroll: true })}
        onclick={() => pick(item)}
      >
        {item.label}{#if item.keys}<kbd aria-hidden="true">{item.keys}</kbd>{/if}
      </button>
    {/each}
  {/each}
</div>

<style>
  .menu {
    position: fixed;
    inset: auto;
    margin: 0;
    min-width: 220px;
    padding: 4px;
    border: 1px solid var(--line-strong);
    border-radius: var(--radius);
    background: var(--surface);
    color: var(--ink);
    box-shadow: 0 8px 24px var(--shadow);
    outline: none;
  }
  .line {
    height: 1px;
    margin: 4px 0;
    background: var(--line);
  }
  button {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 32px;
    width: 100%;
    padding: 6px 10px;
    border: 0;
    border-radius: var(--radius);
    background: none;
    color: inherit;
    font: inherit;
    font-size: 13px;
    text-align: left;
    cursor: default;
  }
  button:focus {
    background: var(--hover);
    outline: none;
  }
  .danger {
    color: var(--err);
  }
  button:disabled {
    color: var(--muted);
    opacity: 0.6;
  }
  kbd {
    font: inherit;
    font-size: 12px;
    color: var(--muted);
  }
</style>
