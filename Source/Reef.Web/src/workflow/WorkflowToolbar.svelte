<script lang="ts">
  import { onMount } from 'svelte';
  import { MiniMap, Panel, useNodesInitialized, useSvelteFlow, type XYPosition } from '@xyflow/svelte';
  import {
    BroomSparkles,
    ListChecks,
    LoaderCircle,
    Maximize,
    Play,
    Plus,
    Redo2,
    StickyNote,
    Undo2,
    ZoomIn,
    ZoomOut,
    Square,
  } from '@lucide/svelte';
  import { tooltip } from '../lib/tooltip';
  import type { WorkflowNodeDefinition } from '../models/WorkflowNodeDefinition';
  import type { StepLink } from '../models/StepLink';
  import { PALETTE_ID } from './graph';
  import StepPicker from './StepPicker.svelte';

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
    setupOpen,
    issueCount,
    onsetup,
    onlink,
    onadd,
    onnote,
    onrun,
    onstop,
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
    setupOpen: boolean;
    issueCount: number;
    onsetup: () => void;
    onlink: (id: string) => void;
    onadd: (type: string) => void;
    onnote: () => void;
    onrun: () => void;
    onstop?: () => void;
    onundo: () => void;
    onredo: () => void;
    ontidy: () => void;
    onclose: () => void;
    register: (toFlow: (p: XYPosition) => XYPosition, reveal: (id: string, panel: number) => void, fit: () => void) => void;
  } = $props();

  const flow = useSvelteFlow();
  const motion = (ms: number) => (matchMedia('(prefers-reduced-motion: reduce)').matches ? 0 : ms);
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
        duration: motion(200),
      });
  }

  const initialized = useNodesInitialized();
  const showMap = $derived(initialized.current && flow.getNodes().length > 8);
  let fitted = false;

  // The overview covers the bottom right corner of a wide canvas
  function fitPadding() {
    const wide = (document.querySelector('.svelte-flow')?.clientWidth ?? 0) > 1000;
    return { top: '48px', right: '48px', bottom: showMap && wide ? '180px' : '48px', left: readonly ? '48px' : '80px' } as const;
  }

  onMount(() =>
    register(
      (p) => flow.screenToFlowPosition(p),
      reveal,
      () =>
        flow.fitView({
          padding: { top: '150px', right: '48px', bottom: '32px', left: '96px' },
          maxZoom: 1,
          minZoom: 0.3,
          duration: motion(200),
        }),
    ),
  );

  $effect(() => {
    if (!initialized.current || fitted) return;
    fitted = true;
    setTimeout(() => {
      flow.fitView({ padding: fitPadding(), maxZoom: 1, minZoom: 0.45 }).then(() => {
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

{#if catalog.length && showMap}<div class="map"><MiniMap position="bottom-right" pannable zoomable ariaLabel="Overview" /></div>{/if}
<Panel position="bottom-left">
  <div class={['bar', { zoom: !readonly }]} role="toolbar" aria-label="Zoom">
    <button
      type="button"
      class="tb icon"
      aria-label="Fit"
      {@attach tooltip(() => 'Fit')}
      onclick={() => flow.fitView({ padding: fitPadding(), maxZoom: 1, duration: motion(200) })}
    >
      <Maximize size={15} />
    </button>
    <button
      type="button"
      class="tb icon"
      aria-label="Zoom in"
      {@attach tooltip(() => 'Zoom in')}
      onclick={() => flow.zoomIn({ duration: motion(150) })}
    >
      <ZoomIn size={15} />
    </button>
    <button
      type="button"
      class="tb icon"
      aria-label="Zoom out"
      {@attach tooltip(() => 'Zoom out')}
      onclick={() => flow.zoomOut({ duration: motion(150) })}
    >
      <ZoomOut size={15} />
    </button>
    <button
      type="button"
      class="tb num"
      {@attach tooltip(() => 'Reset zoom to 100%')}
      onclick={() => flow.setViewport({ ...flow.getViewport(), zoom: 1 }, { duration: motion(200) })}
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
    <div class="bar canvas-bar" role="toolbar" aria-label="Canvas">
      <button type="button" class="add" popovertarget={PALETTE_ID} {@attach tooltip(() => 'Add step (/)')}>
        <Plus size={14} />Add step
      </button>
      <button type="button" class="tb note" aria-label="Add note" {@attach tooltip(() => 'Add note (Shift S)')} onclick={onnote}>
        <StickyNote size={15} /><span class="label">Add note</span>
      </button>
      <button
        type="button"
        class="tb note"
        aria-pressed={setupOpen}
        aria-label={issueCount ? `Setup, ${issueCount} open` : 'Setup'}
        {@attach tooltip(() => 'Check what this workflow still needs')}
        onclick={onsetup}
      >
        <ListChecks size={15} /><span class="label">Setup</span>{#if issueCount}<span class="open">{issueCount}</span>{/if}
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
      <button
        type="button"
        class="tb run"
        aria-label="Run workflow"
        aria-busy={live}
        disabled={running || live}
        {@attach tooltip(() => runHint)}
        onclick={onrun}
      >
        {#if live}<LoaderCircle size={14} />{:else}<Play size={14} />{/if}<span class="label">Run workflow</span>
      </button>
      {#if live && onstop}
        <button type="button" class="tb icon" aria-label="Stop run" {@attach tooltip(() => 'Stop run')} onclick={onstop}>
          <Square size={14} />
        </button>
      {/if}
    </div>
    <StepPicker {catalog} {links} {onlink} {onadd} {onclose} />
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
  .canvas-bar {
    anchor-name: --workflow-bar;
  }
  @container canvas (max-width: 1000px) {
    .map {
      display: none;
    }
    .zoom {
      margin-bottom: 52px;
    }
  }
  @container canvas (max-width: 560px) {
    .label {
      display: none;
    }
  }
  .add {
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
  .open {
    font-family: var(--mono);
    font-size: 12px;
    color: var(--err);
  }
  .tb[aria-pressed='true'] {
    background: var(--hover);
    color: var(--ink);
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
</style>
