<script lang="ts">
  import { Handle, Position, type NodeProps } from '@xyflow/svelte';
  import { Copy, Play, Plus, Power, Settings2, Trash2, Zap } from '@lucide/svelte';
  import StatusMark, { type StatusKind } from '../components/StatusMark.svelte';
  import { tooltip } from '../lib/tooltip';
  import { stepIcon } from '../editor/icons';
  import { portLabel, portsHeight } from './graph';

  interface CardData {
    label: string;
    name: string;
    named: boolean;
    icon: string;
    summary: string;
    inputs: string[];
    outputs: string[];
    invalid: boolean;
    trigger: boolean;
    webhook: boolean;
    busy: boolean;
    start: () => void;
    status: StatusKind | null;
    result: string;
    error: string | null;
    arrived?: number;
    stale: boolean;
    disabled: boolean;
    open: string[];
    canRun: boolean;
    readonly: boolean;
    note: string;
    run: () => void;
    toggle: () => void;
    duplicate: () => void;
    remove: () => void;
    append: (port: string) => void;
  }

  let { data, selected }: NodeProps = $props();
  const card = $derived(data as unknown as CardData);
  const Icon = $derived(stepIcon(card.icon));
  const offset = (index: number, count: number) => `${((index + 1) * 100) / (count + 1)}%`;
</script>

<div
  class={[
    'card',
    {
      selected,
      invalid: card.invalid,
      failed: card.status === 'err' && !card.stale,
      warned: card.status === 'warn' && !card.stale,
      done: card.status === 'ok' && !card.stale,
      running: card.status === 'run',
      arrived: card.arrived !== undefined,
      trigger: card.trigger,
      named: card.named,
      off: card.disabled,
    },
  ]}
  style:--lap-delay={card.arrived === undefined ? null : `${card.arrived}ms`}
  style:min-height={`${portsHeight(card.outputs.length)}px`}
  aria-invalid={card.invalid ? 'true' : undefined}
>
  {#if card.trigger && !card.readonly && !card.disabled}
    <button
      class="start nodrag nopan"
      type="button"
      aria-label={card.webhook ? 'Open webhook' : 'Run workflow'}
      disabled={card.busy}
      onclick={(e) => (e.stopPropagation(), card.start())}
      ondblclick={(e) => e.stopPropagation()}
    >
      <span class="glyph">
        <Zap size={14} />
        {#if card.webhook}<Settings2 size={14} />{:else}<Play size={13} fill="currentColor" />{/if}
      </span>
      <span class="verb">{card.webhook ? 'Open' : 'Run'}</span>
    </button>
  {/if}
  {#if !card.readonly}<div class="actions nodrag" role="toolbar" aria-label="Step actions">
      {#if card.canRun}
        <button
          type="button"
          class="play"
          aria-label="Run step"
          {@attach tooltip(() => 'Run this step with its input rows')}
          onclick={(e) => (e.stopPropagation(), card.run())}
        >
          <Play size={13} />
        </button>
      {/if}
      <button
        type="button"
        aria-label={card.disabled ? 'Enable' : 'Disable'}
        aria-pressed={card.disabled}
        {@attach tooltip(() => (card.disabled ? 'Enable (D)' : card.trigger ? 'Disable trigger (D)' : 'Disable step (D)'))}
        onclick={(e) => (e.stopPropagation(), card.toggle())}
      >
        <Power size={13} />
      </button>
      <button
        type="button"
        class="duplicate"
        aria-label="Duplicate"
        {@attach tooltip(() => 'Duplicate')}
        onclick={(e) => (e.stopPropagation(), card.duplicate())}
      >
        <Copy size={13} />
      </button>
      <button
        type="button"
        class="danger"
        aria-label="Delete"
        {@attach tooltip(() => 'Delete (Del)')}
        onclick={(e) => (e.stopPropagation(), card.remove())}
      >
        <Trash2 size={13} />
      </button>
    </div>{/if}
  {#each card.inputs as port, i (port)}
    <Handle type="target" position={Position.Left} id={port} style="top: {offset(i, card.inputs.length)}" />
    {#if card.inputs.length > 1}<span class="port in" style="top: {offset(i, card.inputs.length)}">{port}</span>{/if}
  {/each}
  <div class="head">
    <span class="icon"><Icon size={16} strokeWidth={1.75} /></span>
    <span class="title">{card.name}</span>
    {#if card.disabled}<span class="flag">Off</span>{/if}
    {#if card.status && !card.result}<StatusMark kind={card.status} />{/if}
  </div>
  {#if card.summary}<div class="body">{card.summary}</div>{/if}
  {#if card.status && card.result}
    <div class={['foot', { stale: card.stale }]} {@attach tooltip(() => (card.stale ? 'From the run before your changes' : card.error))}>
      <StatusMark kind={card.status} />
      <span class="text">{card.result}</span>
    </div>
  {/if}
  {#each card.outputs as port, i (port)}
    <Handle type="source" position={Position.Right} id={port} style="top: {offset(i, card.outputs.length)}" />
    {#if card.outputs.length > 1 || !card.readonly}
      <span class="port out" style="top: {offset(i, card.outputs.length)}">
        {#if card.outputs.length > 1}<span class="name">{portLabel(port)}</span>{/if}
        {#if !card.readonly}
          <button
            type="button"
            class={['append nodrag', { linked: !card.open.includes(port), roomy: card.outputs.length < 4 }]}
            aria-label="Add or connect a step after {portLabel(port)}"
            {@attach tooltip(() => 'Add or connect a step')}
            onclick={(e) => (e.stopPropagation(), card.append(port))}
          >
            <Plus size={12} />
          </button>
        {/if}
      </span>
    {/if}
  {/each}
  {#if card.note}<p class="note">{card.note}</p>{/if}
</div>

<style>
  .card {
    position: relative;
    width: 220px;
    background: var(--surface);
    border: 1px solid var(--line-strong);
    border-radius: var(--radius);
    color: var(--ink);
    font-family: var(--font);
    cursor: pointer;
    transition:
      border-color 200ms ease-out,
      box-shadow 160ms ease-out;
  }
  .card:hover {
    border-color: var(--muted);
  }
  .card.done {
    border-color: var(--ok);
  }
  .card.warned {
    border-color: var(--warn);
  }
  .card.selected {
    border: 2px solid var(--accent);
    margin: -1px;
  }
  .card.arrived:not(.selected) {
    animation: settle 480ms var(--lap-delay) backwards;
  }
  .card.arrived .foot {
    animation: reveal 200ms calc(var(--lap-delay) + 280ms) backwards;
  }
  .card.running::before,
  .card.arrived::before {
    content: '';
    position: absolute;
    inset: -2px;
    padding: 2px;
    border-radius: calc(var(--radius) + 1px);
    background: conic-gradient(from var(--turn), var(--accent), var(--line-strong) 50%, var(--accent));
    mask:
      linear-gradient(#000 0 0) content-box exclude,
      linear-gradient(#000 0 0);
    pointer-events: none;
  }
  .card.running::before {
    animation: turn 1.2s linear infinite;
  }
  .card.arrived:not(.running)::before {
    opacity: 0;
    animation:
      turn 480ms var(--lap-delay) ease-out,
      lap 480ms var(--lap-delay);
  }
  @property --turn {
    syntax: '<angle>';
    inherits: false;
    initial-value: 0deg;
  }
  @keyframes turn {
    to {
      --turn: 360deg;
    }
  }
  @keyframes lap {
    0%,
    60% {
      opacity: 1;
    }
  }
  @keyframes settle {
    0%,
    60% {
      border-color: var(--line-strong);
    }
  }
  @keyframes reveal {
    from {
      opacity: 0;
    }
  }
  @media (prefers-reduced-motion: reduce) {
    .card.running::before {
      animation: none;
    }
    .card.arrived:not(.running)::before {
      animation: lap 480ms var(--lap-delay);
    }
  }
  .card.invalid,
  .card.failed {
    border-color: var(--err);
  }
  .card.failed.selected {
    box-shadow:
      0 0 0 2px var(--bg),
      0 0 0 4px var(--accent);
  }
  :global(.svelte-flow__node.dragging) .card:not(.failed.selected) {
    box-shadow: 0 8px 20px var(--shadow);
  }
  .head {
    display: flex;
    align-items: center;
    gap: 10px;
    padding: 11px 14px;
    border-bottom: 1px solid var(--line);
  }
  .icon {
    display: inline-flex;
    color: var(--soft);
  }
  .selected .icon {
    color: var(--accent);
  }
  .invalid .icon {
    color: var(--err);
  }
  .title {
    flex: 1;
    font-size: 14px;
    font-weight: 600;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }
  .body {
    padding: 9px 14px;
    font-size: 13px;
    color: var(--muted);
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }
  .foot {
    display: flex;
    align-items: center;
    gap: 6px;
    padding: 7px 14px;
    border-top: 1px solid var(--line);
    font-size: 12px;
    color: var(--muted);
  }
  .foot.stale {
    opacity: 0.55;
  }
  .foot .text {
    flex: 1;
    min-width: 0;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }
  .port {
    position: absolute;
    display: flex;
    align-items: center;
    gap: 6px;
    transform: translateY(-50%);
    font-size: 11px;
    color: var(--muted);
    pointer-events: none;
    white-space: nowrap;
  }
  .append {
    pointer-events: auto;
    display: inline-flex;
    padding: 2px;
    border: 1px solid var(--line-strong);
    border-radius: var(--radius);
    background: var(--surface);
    color: var(--soft);
    cursor: pointer;
  }
  .append.roomy {
    padding: 5px;
  }
  .name {
    padding: 0 3px;
    background: var(--bg);
  }
  .append.linked {
    opacity: 0;
  }
  .card:is(:hover, :focus-within, .selected) .append.linked,
  :global(.svelte-flow__node:focus-visible) .append.linked {
    opacity: 1;
  }
  .note {
    position: absolute;
    top: 100%;
    left: 0;
    right: 0;
    margin: 6px 0 0;
    display: -webkit-box;
    -webkit-box-orient: vertical;
    -webkit-line-clamp: 2;
    line-clamp: 2;
    overflow: hidden;
    font-size: 12px;
    line-height: 16px;
    color: var(--muted);
    white-space: pre-line;
    pointer-events: none;
  }
  .append:hover {
    border-color: var(--accent);
    color: var(--accent);
  }
  .start {
    position: absolute;
    top: 50%;
    right: 100%;
    transform: translateY(-50%);
    display: flex;
    align-items: center;
    padding: 0 7px;
    height: 28px;
    border: 0;
    background: transparent;
    clip-path: polygon(7px 0, 100% 0, 100% 100%, 0 100%, 0 7px);
    color: var(--cta);
    font-size: 12px;
    font-weight: 500;
    cursor: pointer;
    transition:
      background-color 160ms,
      color 160ms;
  }
  .glyph {
    display: grid;
    place-items: center;
    width: 14px;
  }
  .glyph :global(svg) {
    grid-area: 1 / 1;
    transition:
      opacity 140ms,
      transform 180ms ease-out;
  }
  .glyph :global(svg:last-child) {
    opacity: 0;
    transform: translateX(-4px);
  }
  .verb {
    max-width: 0;
    opacity: 0;
    overflow: hidden;
    transition:
      max-width 200ms ease-out,
      opacity 120ms,
      margin 200ms ease-out;
  }
  .card:hover .start:enabled,
  .start:focus-visible {
    color: var(--on-cta);
    background: var(--cta);
    & .glyph :global(svg:first-child) {
      opacity: 0;
      transform: translateX(4px);
    }
    & .glyph :global(svg:last-child) {
      opacity: 1;
      transform: none;
    }
    & .verb {
      max-width: 36px;
      margin-left: 5px;
      opacity: 1;
    }
  }
  .start:disabled {
    opacity: 0.45;
    cursor: wait;
  }
  @media (prefers-reduced-motion: reduce) {
    .start,
    .verb,
    .glyph :global(svg) {
      transition: none;
    }
  }
  .actions {
    position: absolute;
    bottom: 100%;
    right: 0;
    display: flex;
    padding-bottom: 3px;
    pointer-events: none;
    opacity: 0;
  }
  .card:hover .actions,
  .card:focus-within .actions,
  :global(.svelte-flow__node:focus-visible) .actions {
    pointer-events: auto;
    opacity: 1;
  }
  .actions button {
    display: grid;
    place-items: center;
    width: 28px;
    height: 28px;
    padding: 0;
    border: 0;
    background: transparent;
    color: var(--soft);
    cursor: pointer;
  }
  .actions button:is(:hover, :focus-visible),
  .actions button[aria-pressed='true'] {
    color: var(--cta);
  }
  .actions .danger:is(:hover, :focus-visible) {
    color: var(--err);
  }
  @media (prefers-reduced-motion: no-preference) {
    .actions {
      transition: opacity 140ms;
    }
    .actions button {
      transform: translateY(4px);
      transition:
        transform 180ms ease-out,
        color 120ms;
    }
    .card:is(:hover, :focus-within) .actions button,
    :global(.svelte-flow__node:focus-visible) .actions button {
      transform: none;
    }
    .actions button :global(svg) {
      transition: transform 180ms ease-out;
    }
    .play:is(:hover, :focus-visible) :global(svg) {
      transform: translateX(2px) scale(1.12);
    }
    .actions [aria-pressed]:is(:hover, :focus-visible) :global(svg) {
      transform: rotate(25deg);
    }
    .duplicate:is(:hover, :focus-visible) :global(svg) {
      transform: translate(1px, -2px);
    }
    .danger:is(:hover, :focus-visible) :global(svg) {
      transform: rotate(-12deg);
    }
  }
  .off .head,
  .off .body {
    opacity: 0.5;
  }
  .off {
    border-style: dashed;
  }
  .flag {
    font-size: 11px;
    color: var(--muted);
  }
  .port.out {
    left: 100%;
    padding-left: 10px;
  }
  .port.out:has(.append) {
    pointer-events: auto;
  }
  .port.in {
    right: calc(100% + 10px);
  }
  .card :global(.svelte-flow__handle) {
    z-index: 1;
    width: 10px;
    height: 10px;
    background: var(--surface);
    border: 1.5px solid var(--edge);
    transition: box-shadow 120ms ease-out;
  }
  .card :global(.svelte-flow__handle:hover),
  .card :global(.svelte-flow__handle.connectingto) {
    border-color: var(--accent);
    background: var(--accent-soft);
  }
  .card :global(.svelte-flow__handle.connectingto) {
    background: var(--accent);
    box-shadow: 0 0 0 5px color-mix(in srgb, var(--accent) 25%, transparent);
  }
  @media (prefers-reduced-motion: reduce) {
    .card,
    .card :global(.svelte-flow__handle) {
      transition: none;
    }
  }
</style>
