<script lang="ts">
  import { onMount } from 'svelte';
  import { MiniMap, Panel, useNodesInitialized, useSvelteFlow, type XYPosition } from '@xyflow/svelte';
  import { BroomSparkles, Check, LoaderCircle, Maximize, Play, Plus, Redo2, StickyNote, Undo2, ZoomIn, ZoomOut } from '@lucide/svelte';
  import { tooltip } from '../lib/tooltip';
  import { stepIcon } from '../editor/icons';
  import type { WorkflowNodeDefinition } from '../models/WorkflowNodeDefinition';
  import type { StepLink } from '../models/StepLink';
  import { GROUPS, PALETTE_ID } from './graph';

  let {
    catalog,
    zoom,
    canUndo,
    canRedo,
    readonly = false,
    running,
    live,
    runHint,
    links,
    onlink,
    onadd,
    onnote,
    onrun,
    onundo,
    onredo,
    ontidy,
    onclose,
    register,
  }: {
    catalog: WorkflowNodeDefinition[];
    zoom: number;
    canUndo: boolean;
    canRedo: boolean;
    readonly?: boolean;
    running: boolean;
    live: boolean;
    runHint: string;
    links: StepLink[];
    onlink: (id: string) => void;
    onadd: (type: string) => void;
    onnote: () => void;
    onrun: () => void;
    onundo: () => void;
    onredo: () => void;
    ontidy: () => void;
    onclose: () => void;
    register: (toFlow: (p: XYPosition) => XYPosition, reveal: (id: string, panel: number) => void, fit: () => void) => void;
  } = $props();

  const flow = useSvelteFlow();
  const fitPadding = $derived(readonly ? '48px' : ({ x: '48px', y: '48px', left: '80px' } as const));
  let menu = $state<HTMLElement>();
  let filter = $state('');
  let active = $state(0);
  let search = $state<HTMLInputElement>();
  const matches = (d: WorkflowNodeDefinition) => `${d.label} ${d.group} ${d.tooltip}`.toLowerCase().includes(filter.trim().toLowerCase());
  const groups = $derived(
    GROUPS.map((g) => ({ name: g, nodes: catalog.filter((d) => d.group === g && matches(d)) })).filter((g) => g.nodes.length),
  );
  const targets = $derived(links.filter((l) => l.name.toLowerCase().includes(filter.trim().toLowerCase())));
  const flat = $derived([
    ...targets.map((l) => ({ key: `link:${l.id}`, run: () => onlink(l.id) })),
    ...groups.flatMap((g) => g.nodes.map((n) => ({ key: n.type, run: () => onadd(n.type) }))),
  ]);
  const hover = (key: string) => (active = flat.findIndex((f) => f.key === key));

  function pick(key: string) {
    flat.find((f) => f.key === key)?.run();
    menu?.hidePopover();
  }

  function onsearchkey(e: KeyboardEvent) {
    if (e.key === 'ArrowDown') {
      e.preventDefault();
      active = Math.min(flat.length - 1, active + 1);
    } else if (e.key === 'ArrowUp') {
      e.preventDefault();
      active = Math.max(0, active - 1);
    } else if (e.key === 'Enter' && flat[active]) {
      e.preventDefault();
      pick(flat[active].key);
    }
  }

  // Keep the selected step clear of the panel
  function reveal(id: string, panel: number) {
    const node = flow.getNode(id);
    const pane = document.querySelector('.svelte-flow');
    if (!node || !pane) return;
    const { x, zoom: scale } = flow.getViewport();
    const left = node.position.x * scale + x;
    const right = (node.position.x + (node.measured?.width ?? 220)) * scale + x;
    const room = pane.clientWidth - panel;
    if (right > room - 32 || left < 32)
      flow.setCenter(node.position.x + (node.measured?.width ?? 220) / 2 + panel / 2 / scale, node.position.y + 40, {
        zoom: scale,
        duration: 200,
      });
  }

  const initialized = useNodesInitialized();
  const showMap = $derived(initialized.current && flow.getNodes().length > 8);
  let fitted = false;

  onMount(() =>
    register(
      (p) => flow.screenToFlowPosition(p),
      reveal,
      () =>
        flow.fitView({ padding: { top: '150px', right: '48px', bottom: '32px', left: '96px' }, maxZoom: 1, minZoom: 0.3, duration: 200 }),
    ),
  );

  $effect(() => {
    if (!initialized.current || fitted) return;
    fitted = true;
    setTimeout(() => {
      flow.fitView({ padding: fitPadding, maxZoom: 1, minZoom: 0.45 }).then(() => {
        const data = (n: { data: unknown }) => n.data as { trigger?: boolean; status?: string | null };
        const failed = flow.getNodes().find((n) => data(n).status === 'err');
        const start = flow.getNodes().find((n) => data(n).trigger);
        const { zoom } = flow.getViewport();
        const pane = document.querySelector('.svelte-flow')?.clientWidth ?? 0;
        if (failed && zoom < 0.6) flow.setCenter(failed.position.x + 110, failed.position.y + 60, { zoom: 0.6 });
        else if (zoom <= 0.45 && start) flow.setCenter(start.position.x + pane / 2 / zoom - 80, start.position.y + 40, { zoom });
      });
    }, 50);
  });
</script>

{#if catalog.length && showMap}<MiniMap position="bottom-right" pannable zoomable ariaLabel="Overview" />{/if}
<Panel position="bottom-left">
  <div class={['bar', { zoom: !readonly }]} role="toolbar" aria-label="Zoom">
    <button
      type="button"
      class="tb icon"
      aria-label="Fit"
      {@attach tooltip(() => 'Fit')}
      onclick={() => flow.fitView({ padding: fitPadding, maxZoom: 1, minZoom: 0.4, duration: 200 })}
    >
      <Maximize size={15} />
    </button>
    <button
      type="button"
      class="tb icon"
      aria-label="Zoom in"
      {@attach tooltip(() => 'Zoom in')}
      onclick={() => flow.zoomIn({ duration: 150 })}
    >
      <ZoomIn size={15} />
    </button>
    <button
      type="button"
      class="tb icon"
      aria-label="Zoom out"
      {@attach tooltip(() => 'Zoom out')}
      onclick={() => flow.zoomOut({ duration: 150 })}
    >
      <ZoomOut size={15} />
    </button>
    <button
      type="button"
      class="tb num"
      {@attach tooltip(() => 'Reset zoom to 100%')}
      onclick={() => flow.setViewport({ ...flow.getViewport(), zoom: 1 }, { duration: 200 })}
    >
      {Math.round(zoom * 100)}%
    </button>
    {#if !readonly}<button
        type="button"
        class="tb icon"
        aria-label="Tidy up"
        {@attach tooltip(() => 'Tidy up (Shift Alt T)')}
        onclick={ontidy}
      >
        <BroomSparkles size={15} />
      </button>{/if}
  </div>
</Panel>
{#if !readonly}<Panel position="bottom-center">
    <div class="bar" role="toolbar" aria-label="Canvas">
      <button type="button" class="add" popovertarget={PALETTE_ID} {@attach tooltip(() => 'Add step (/)')}>
        <Plus size={14} />Add step
      </button>
      <button type="button" class="tb note" aria-label="Add note" {@attach tooltip(() => 'Add note (Shift S)')} onclick={onnote}>
        <StickyNote size={15} />Add note
      </button>
      <span class="sep" aria-hidden="true"></span>
      <button type="button" class="tb icon" aria-label="Undo" disabled={!canUndo} {@attach tooltip(() => 'Undo (Ctrl Z)')} onclick={onundo}>
        <Undo2 size={15} />
      </button>
      <button
        type="button"
        class="tb icon"
        aria-label="Redo"
        disabled={!canRedo}
        {@attach tooltip(() => 'Redo (Ctrl Shift Z)')}
        onclick={onredo}
      >
        <Redo2 size={15} />
      </button>
      <span class="sep" aria-hidden="true"></span>
      <button type="button" class="tb run" aria-busy={live} disabled={running || live} {@attach tooltip(() => runHint)} onclick={onrun}>
        {#if live}<LoaderCircle size={14} />{:else}<Play size={14} />{/if}Run workflow
      </button>
    </div>
    <div
      id={PALETTE_ID}
      popover
      bind:this={menu}
      class="menu"
      aria-label="Steps"
      ontoggle={(e) => {
        if ((e as ToggleEvent).newState === 'closed') onclose();
        else {
          filter = '';
          active = 0;
          search?.focus();
        }
      }}
    >
      <input
        bind:this={search}
        bind:value={filter}
        type="search"
        class="filter"
        placeholder="Find a step"
        aria-label="Find a step"
        oninput={() => (active = 0)}
        onkeydown={onsearchkey}
      />
      {#if !flat.length}<p class="none">No match</p>{/if}
      {#if targets.length}
        <h2>On the canvas</h2>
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
            <Icon size={15} /><span>{link.name}</span>{#if link.connected}<Check size={14} />{/if}
          </button>
        {/each}
      {/if}
      {#each groups as group (group.name)}
        <h2>{group.name}</h2>
        {#each group.nodes as def (def.type)}
          {const Icon = $derived(stepIcon(def.icon))}
          <button
            type="button"
            draggable="true"
            class={{ active: flat[active]?.key === def.type }}
            onmouseenter={() => hover(def.type)}
            {@attach tooltip(() => ({ text: def.tooltip, placement: 'right' }))}
            ondragstart={(e) => {
              e.dataTransfer?.setData('application/x-reef-node', def.type);
              if (e.dataTransfer) e.dataTransfer.effectAllowed = 'copy';
              menu?.hidePopover();
            }}
            onclick={() => pick(def.type)}
          >
            <Icon size={15} />{def.label}
          </button>
        {/each}
      {/each}
    </div>
  </Panel>{/if}

<style>
  .bar {
    display: flex;
    align-items: center;
    gap: 4px;
    padding: 4px;
    background: var(--surface);
    border: 1px solid var(--line-strong);
    border-radius: var(--radius);
    box-shadow: 0 2px 8px var(--shadow);
  }
  @container canvas (max-width: 820px) {
    .zoom {
      margin-bottom: 52px;
    }
  }
  .add {
    anchor-name: --workflow-add;
    white-space: nowrap;
    display: flex;
    align-items: center;
    gap: 6px;
    padding: 7px 12px;
    border: 0;
    border-radius: var(--radius);
    background: var(--cta);
    color: var(--on-cta);
    font: inherit;
    font-size: 13px;
    font-weight: 500;
    cursor: pointer;
  }
  .tb {
    display: inline-flex;
    align-items: center;
    white-space: nowrap;
    padding: 7px 10px;
    border: 0;
    border-radius: var(--radius);
    background: transparent;
    color: var(--soft);
    font: inherit;
    font-size: 13px;
    cursor: pointer;
  }
  .tb.icon {
    padding: 7px;
  }
  .tb.note {
    gap: 6px;
  }
  .tb.run {
    gap: 6px;
    color: var(--ink);
    font-weight: 500;
  }
  .tb.num {
    font-family: var(--mono);
    font-size: 12px;
    min-width: 56px;
    justify-content: center;
  }
  .tb:hover:not(:disabled) {
    background: var(--hover);
    color: var(--ink);
  }
  .tb:disabled {
    color: var(--muted);
    opacity: 0.5;
    cursor: default;
  }
  .tb.run[aria-busy='true'] {
    color: var(--accent-ink);
    opacity: 1;
    cursor: progress;
  }
  .tb.run[aria-busy='true'] :global(svg) {
    animation: spin 0.7s linear infinite;
  }
  @media (prefers-reduced-motion: reduce) {
    .tb.run[aria-busy='true'] :global(svg) {
      animation-duration: 2s;
    }
  }
  .sep {
    width: 1px;
    height: 20px;
    background: var(--line-strong);
    margin: 0 2px;
  }
  .menu {
    position: fixed;
    inset: auto auto 76px 50%;
    transform: translateX(-50%);
    margin: 0;
  }
  @supports (position-anchor: --a) {
    .menu {
      position-anchor: --workflow-add;
      inset: auto auto anchor(top) anchor(left);
      transform: none;
      margin-bottom: 10px;
    }
  }
  .menu {
    width: 280px;
    max-height: 64vh;
    overflow: auto;
    padding: 6px;
    border: 1px solid var(--line-strong);
    border-radius: var(--radius);
    background: var(--surface);
    color: var(--ink);
    box-shadow: 0 8px 24px var(--shadow);
  }
  h2 {
    margin: 10px 10px 4px;
    font-size: 12px;
    font-weight: 600;
    color: var(--muted);
  }
  h2:first-child {
    margin-top: 4px;
  }
  .menu button {
    display: flex;
    align-items: center;
    gap: 10px;
    width: 100%;
    padding: 7px 10px;
    border: 0;
    border-radius: var(--radius);
    background: none;
    font: inherit;
    font-size: 14px;
    color: var(--ink);
    text-align: left;
    cursor: grab;
  }
  .menu .target {
    cursor: pointer;
  }
  .target span {
    flex: 1;
    min-width: 0;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }
  .menu button.active {
    background: var(--hover);
  }
  .filter {
    width: 100%;
    margin-bottom: 4px;
  }
  .none {
    padding: 8px 10px;
    color: var(--muted);
  }
</style>
