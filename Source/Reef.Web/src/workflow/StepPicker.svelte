<script lang="ts">
  import { Check } from '@lucide/svelte';
  import { stepIcon } from '../editor/icons';
  import { tooltip } from '../lib/tooltip';
  import type { StepLink } from '../models/StepLink';
  import type { WorkflowNodeDefinition } from '../models/WorkflowNodeDefinition';
  import { GROUPS, PALETTE_ID } from './graph';

  let {
    catalog,
    links,
    onlink,
    onadd,
    onclose,
  }: {
    catalog: WorkflowNodeDefinition[];
    links: StepLink[];
    onlink: (id: string) => void;
    onadd: (type: string) => void;
    onclose: () => void;
  } = $props();

  const ALL = 'All steps';
  const CANVAS = 'On the canvas';

  let menu = $state<HTMLElement>();
  let list = $state<HTMLElement>();
  let search = $state<HTMLInputElement>();
  let filter = $state('');
  let category = $state(ALL);
  let active = $state(0);

  const term = $derived(filter.trim().toLowerCase());
  const matches = (d: WorkflowNodeDefinition) => `${d.label} ${d.group} ${d.tooltip}`.toLowerCase().includes(term);
  const categories = $derived([ALL, ...(links.length ? [CANVAS] : []), ...GROUPS.filter((g) => catalog.some((d) => d.group === g))]);
  const shows = (name: string) => category === ALL || category === name;
  const targets = $derived(shows(CANVAS) ? links.filter((l) => l.name.toLowerCase().includes(term)) : []);
  const groups = $derived(
    GROUPS.filter(shows)
      .map((g) => ({ name: g, nodes: catalog.filter((d) => d.group === g && matches(d)) }))
      .filter((g) => g.nodes.length),
  );
  const flat = $derived([
    ...targets.map((l) => ({ key: `link:${l.id}`, run: () => onlink(l.id) })),
    ...groups.flatMap((g) => g.nodes.map((n) => ({ key: n.type, run: () => onadd(n.type) }))),
  ]);
  const hover = (key: string) => (active = flat.findIndex((f) => f.key === key));

  function open(name: string) {
    category = name;
    filter = '';
    active = 0;
    list?.scrollTo?.(0, 0);
    search?.focus();
  }

  function pick(key: string) {
    flat.find((f) => f.key === key)?.run();
    menu?.hidePopover();
  }

  function move(to: number) {
    active = Math.max(0, Math.min(flat.length - 1, to));
    list?.querySelectorAll('button')[active]?.scrollIntoView({ block: 'nearest' });
  }

  function onsearchkey(e: KeyboardEvent) {
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
      e.preventDefault();
      move(active + (e.key === 'ArrowDown' ? 1 : -1));
    } else if (e.key === 'Enter' && flat[active]) {
      e.preventDefault();
      pick(flat[active].key);
    }
  }
</script>

<div
  id={PALETTE_ID}
  popover
  bind:this={menu}
  class="menu"
  role="dialog"
  aria-label="Steps"
  ontoggle={(e) => {
    if ((e as ToggleEvent).newState === 'closed') onclose();
    else open(ALL);
  }}
>
  <input
    bind:this={search}
    bind:value={filter}
    type="search"
    placeholder="Find a step"
    aria-label="Find a step"
    oninput={() => {
      category = ALL;
      active = 0;
    }}
    onkeydown={onsearchkey}
  />
  <div class="columns">
    <div class="categories" role="group" aria-label="Categories">
      {#each categories as name (name)}
        <button type="button" aria-pressed={category === name} onclick={() => open(name)}>{name}</button>
      {/each}
    </div>
    <div class="steps" bind:this={list}>
      {#if !flat.length}<p class="none">No match</p>{/if}
      {#if targets.length}
        {#if category === ALL}<h2>{CANVAS}</h2>{/if}
        {#each targets as link (link.id)}
          {const Icon = $derived(stepIcon(link.icon))}
          {const key = $derived(`link:${link.id}`)}
          <button
            type="button"
            class={['target', { active: flat[active]?.key === key }]}
            aria-pressed={link.connected}
            onmouseenter={() => hover(key)}
            {@attach tooltip(() => ({ text: link.connected ? 'Disconnect' : 'Connect', placement: 'right' }))}
            onclick={() => pick(key)}
          >
            <Icon size={16} /><span class="name">{link.name}</span>{#if link.connected}<Check size={14} />{/if}
          </button>
        {/each}
      {/if}
      {#each groups as group (group.name)}
        {#if category === ALL}<h2>{group.name}</h2>{/if}
        {#each group.nodes as def (def.type)}
          {const Icon = $derived(stepIcon(def.icon))}
          <button
            type="button"
            draggable="true"
            class={{ active: flat[active]?.key === def.type }}
            onmouseenter={() => hover(def.type)}
            ondragstart={(e) => {
              e.dataTransfer?.setData('application/x-reef-node', def.type);
              if (e.dataTransfer) e.dataTransfer.effectAllowed = 'copy';
              menu?.hidePopover();
            }}
            onclick={() => pick(def.type)}
          >
            <Icon size={16} /><span class="text">{def.label}<small>{def.tooltip}</small></span>
          </button>
        {/each}
      {/each}
    </div>
  </div>
</div>

<style>
  .menu {
    position: fixed;
    inset: auto auto 76px 50%;
    transform: translateX(-50%);
    margin: 0;
    width: min(640px, calc(100vw - 32px));
    height: min(520px, 64vh);
    padding: 0;
    border: 1px solid var(--line-strong);
    border-radius: var(--radius);
    background: var(--surface);
    color: var(--ink);
    box-shadow: 0 8px 24px var(--shadow);
  }
  .menu:popover-open {
    display: flex;
    flex-direction: column;
  }
  @supports (position-area: top) {
    .menu {
      position-anchor: --workflow-bar;
      position-area: top span-all;
      inset: auto;
      transform: none;
      margin: 0 16px 10px;
    }
  }
  input {
    width: calc(100% - 24px);
    margin: 12px;
  }
  .columns {
    flex: 1;
    min-height: 0;
    display: grid;
    grid-template-columns: 152px 1fr;
    border-top: 1px solid var(--line);
  }
  .categories,
  .steps {
    overflow: auto;
    padding: 6px;
  }
  .categories {
    border-right: 1px solid var(--line);
  }
  h2 {
    margin: 12px 10px 4px;
    font-size: 12px;
    font-weight: 600;
    color: var(--muted);
  }
  h2:first-child {
    margin-top: 4px;
  }
  button {
    display: flex;
    align-items: flex-start;
    gap: 12px;
    width: 100%;
    padding: 8px 10px;
    border: 0;
    border-radius: var(--radius);
    background: none;
    font: inherit;
    font-size: 14px;
    color: var(--ink);
    text-align: left;
    cursor: pointer;
  }
  button[draggable='true'] {
    cursor: grab;
  }
  button :global(svg) {
    flex: none;
    margin-top: 2px;
  }
  .categories button {
    color: var(--soft);
  }
  .categories button:hover,
  .categories button[aria-pressed='true'],
  .steps button.active {
    background: var(--hover);
    color: var(--ink);
  }
  .name {
    flex: 1;
    min-width: 0;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }
  .text {
    min-width: 0;
  }
  small {
    display: block;
    margin-top: 2px;
    font-size: 13px;
    color: var(--soft);
  }
  .none {
    padding: 8px 10px;
    color: var(--muted);
  }
</style>
