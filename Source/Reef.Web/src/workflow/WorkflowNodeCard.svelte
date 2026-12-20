<script lang="ts">
  import { Handle, Position, type NodeProps } from '@xyflow/svelte';
  import { Copy, Play, Plus, Power, Trash2 } from '@lucide/svelte';
  import StatusMark, { type StatusKind } from '../components/StatusMark.svelte';
  import { tooltip } from '../lib/tooltip';
  import { stepIcon } from '../editor/icons';
  import { portLabel } from './graph';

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
    status: StatusKind | null;
    result: string;
    error: string | null;
    arrived?: number;
    stale: boolean;
    disabled: boolean;
    open: string[];
    canRun: boolean;
    readonly: boolean;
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
  aria-invalid={card.invalid ? 'true' : undefined}
>
  {#if !card.readonly}<div class="actions nodrag" role="toolbar" aria-label="Step actions">
      {#if card.canRun}
        <button
          type="button"
          aria-label="Run step"
          {@attach tooltip(() => 'Run this step with its input rows')}
          onclick={(e) => (e.stopPropagation(), card.run())}
        >
          <Play size={13} />
        </button>
      {/if}
      {#if !card.trigger}
        <button
          type="button"
          aria-label={card.disabled ? 'Enable' : 'Disable'}
          aria-pressed={card.disabled}
          {@attach tooltip(() => (card.disabled ? 'Enable (D)' : 'Disable, rows pass through (D)'))}
          onclick={(e) => (e.stopPropagation(), card.toggle())}
        >
          <Power size={13} />
        </button>
      {/if}
      <button
        type="button"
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
    {#if card.outputs.length > 1 || card.open.includes(port)}
      <span class="port out" style="top: {offset(i, card.outputs.length)}">
        {#if card.outputs.length > 1}{portLabel(port)}{/if}
        {#if card.open.includes(port)}
          <button
            type="button"
            class="append nodrag"
            aria-label="Add a step after {portLabel(port)}"
            {@attach tooltip(() => 'Add a step here')}
            onclick={(e) => (e.stopPropagation(), card.append(port))}
          >
            <Plus size={12} />
          </button>
        {/if}
      </span>
    {/if}
  {/each}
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
    transition: border-color 200ms ease-out;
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
  .append:hover {
    border-color: var(--accent);
    color: var(--accent);
  }
  .actions {
    position: absolute;
    bottom: 100%;
    right: 0;
    display: none;
    gap: 2px;
    padding-bottom: 6px;
    cursor: default;
  }
  .card:hover .actions,
  .card:focus-within .actions {
    display: flex;
  }
  .actions button {
    display: inline-flex;
    padding: 5px;
    border: 1px solid var(--line-strong);
    border-radius: var(--radius);
    background: var(--surface);
    color: var(--soft);
    cursor: pointer;
  }
  .actions button:hover {
    color: var(--ink);
    border-color: var(--edge);
  }
  .actions button.danger:hover {
    color: var(--err);
  }
  .actions button[aria-pressed='true'] {
    color: var(--accent);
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
    left: calc(100% + 10px);
  }
  .port.in {
    right: calc(100% + 10px);
  }
  .card :global(.svelte-flow__handle) {
    width: 10px;
    height: 10px;
    background: var(--surface);
    border: 1.5px solid var(--edge);
  }
  .card :global(.svelte-flow__handle:hover),
  .card :global(.svelte-flow__handle.connectingto) {
    border-color: var(--accent);
    background: var(--accent-soft);
  }
</style>
