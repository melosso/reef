<script lang="ts">
  import { BaseEdge, EdgeLabel, getBezierPath, getSmoothStepPath, type EdgeProps } from '@xyflow/svelte';
  import { Plus, Trash2 } from '@lucide/svelte';
  import { tooltip } from '../lib/tooltip';

  let {
    id,
    source,
    target,
    sourceHandleId,
    sourceX,
    sourceY,
    targetX,
    targetY,
    sourcePosition,
    targetPosition,
    selected,
    data,
    markerEnd,
  }: EdgeProps = $props();
  let hovered = $state(false);
  const cramped = $derived(Math.abs(targetX - sourceX) < 70 && Math.abs(targetY - sourceY) < 70);
  const geometry = $derived(
    targetX < sourceX
      ? getSmoothStepPath({ sourceX, sourceY, targetX, targetY, sourcePosition, targetPosition, borderRadius: 6, offset: 28 })
      : getBezierPath({ sourceX, sourceY, targetX, targetY, sourcePosition, targetPosition }),
  );
  // Row counts of a named output sit past its label, on the curve at three quarters
  const branch = $derived(sourceHandleId !== 'main' && targetX >= sourceX);
  const count = $derived(
    branch ? { x: sourceX + (targetX - sourceX) * 0.7, y: sourceY + (targetY - sourceY) * 0.84 } : { x: geometry[1], y: geometry[2] },
  );
  const actions = $derived(
    data as {
      insert: (id: string) => void;
      remove: (id: string) => void;
      rows: string;
      readonly: boolean;
      trace: { node: string | null };
      arrived?: number;
    },
  );
  const traced = $derived(hovered || actions.trace.node === source || actions.trace.node === target);
</script>

<BaseEdge
  path={geometry[0]}
  {markerEnd}
  class={selected ? 'picked' : traced ? 'traced' : ''}
  interactionWidth={24}
  onpointerenter={() => (hovered = true)}
  onpointerleave={() => (hovered = false)}
/>
{#if actions.arrived !== undefined}
  <circle class="dot" r="4" style={`--lap-delay: ${actions.arrived}ms; offset-path: path("${geometry[0]}")`} />
{/if}
{#if actions.rows}
  <EdgeLabel x={count.x} y={count.y} transparent>
    <span class={['rows', { above: !actions.readonly && !branch }]}>{actions.rows}</span>
  </EdgeLabel>
{/if}
<EdgeLabel x={geometry[1]} y={geometry[2]} transparent>
  {#if !actions.readonly}<div class={['tools', 'nopan', { shown: selected || hovered, cramped, below: targetY > sourceY }]}>
      <button
        type="button"
        tabindex={selected ? 0 : -1}
        aria-label="Insert a step here"
        {@attach tooltip(() => 'Insert step')}
        onclick={() => actions.insert(id)}
      >
        <Plus size={13} />
      </button>
      <button
        type="button"
        tabindex={selected ? 0 : -1}
        class="danger"
        aria-label="Delete connection"
        {@attach tooltip(() => 'Delete connection')}
        onclick={() => actions.remove(id)}
      >
        <Trash2 size={13} />
      </button>
    </div>{/if}
</EdgeLabel>

<style>
  .rows {
    display: block;
    padding: 0 4px;
    background: var(--bg);
    color: var(--soft);
    font-size: 11px;
    white-space: nowrap;
  }
  .rows.above {
    position: absolute;
    bottom: 14px;
    left: 50%;
    transform: translateX(-50%);
  }
  .tools {
    display: flex;
    gap: 4px;
    opacity: 0;
    transition: opacity 120ms ease-out;
  }
  .tools.cramped {
    padding-bottom: 30px;
  }
  .tools.cramped.below {
    padding: 30px 0 0;
  }
  .tools.shown,
  .tools:hover,
  .tools:focus-within {
    opacity: 1;
  }
  button {
    display: inline-flex;
    padding: 4px;
    border: 1px solid var(--line-strong);
    border-radius: 50%;
    background: var(--surface);
    color: var(--soft);
    cursor: pointer;
  }
  button:is(:hover, :focus-visible) {
    color: var(--cta);
    border-color: currentColor;
  }
  .danger:is(:hover, :focus-visible) {
    color: var(--err);
  }
  :global(.svelte-flow__edge-path) {
    transition: stroke 120ms ease-out;
  }
  :global(.svelte-flow__edge-path.traced) {
    stroke: var(--soft);
    stroke-width: 2;
  }
  :global(.svelte-flow__edge-path.picked) {
    stroke: var(--accent);
  }
  /* The dot lands when the card shows its result */
  .dot {
    fill: var(--cta);
    opacity: 0;
    pointer-events: none;
    animation: travel 280ms var(--lap-delay) cubic-bezier(0.4, 0, 0.3, 1);
  }
  @keyframes travel {
    from {
      offset-distance: 0%;
      opacity: 1;
    }
    to {
      offset-distance: 100%;
      opacity: 1;
    }
  }
  @media (prefers-reduced-motion: reduce) {
    .dot {
      animation: none;
    }
    :global(.svelte-flow__edge-path) {
      transition: none;
    }
  }
</style>
