<script lang="ts">
  import { untrack } from 'svelte';
  import { ChevronDown, ChevronUp } from '@lucide/svelte';
  import StatusMark from '../components/StatusMark.svelte';
  import { stepIcon } from '../editor/icons';
  import { formatDateTime, formatRelative } from '../lib/format';
  import { copyText } from '../lib/notify';
  import { runOutcome, shownStatus } from '../lib/runOutcome';
  import { statusKind, statusLabel } from '../lib/status';
  import { tooltip } from '../lib/tooltip';
  import type { WorkflowExecution } from '../models/WorkflowExecution';
  import RequestView from './RequestView.svelte';
  import StepOutput from './StepOutput.svelte';
  import ItemsTable from './ItemsTable.svelte';
  import { samples } from './graph';

  let {
    run,
    live = false,
    arrived = {},
    pinned,
    open = $bindable(),
    height = $bindable(),
    focus,
    titleOf,
    iconOf,
    typeOf,
    onselect,
    onlatest,
  }: {
    run: WorkflowExecution | null;
    live?: boolean;
    arrived?: Record<string, number>;
    pinned: boolean;
    open: boolean;
    height: number;
    focus: string | null;
    titleOf: (nodeId: string) => string;
    iconOf: (nodeId: string) => string;
    typeOf: (nodeId: string) => string;
    onselect: (nodeId: string) => void;
    onlatest: () => void;
  } = $props();

  let picked = $state<string | null>(null);
  let side = $state<'request' | 'input' | 'output'>('output');
  const lastStep = $derived(run?.nodes.filter((s) => s.status !== 'Skipped').at(-1));
  const step = $derived.by(() => {
    const steps = run?.nodes ?? [];
    return (
      steps.find((s) => s.id === picked) ??
      steps.filter((s) => s.nodeId === focus).at(-1) ??
      steps.find((s) => s.status === 'Failed') ??
      steps.find((s) => s.status === 'Warning') ??
      lastStep ??
      steps.at(-1) ??
      null
    );
  });
  $effect(() => {
    void run?.id;
    picked = null;
  });
  $effect(() => {
    const id = focus;
    if (id && untrack(() => run?.nodes.find((s) => s.id === picked)?.nodeId) !== id) picked = null;
  });
  const hasInput = $derived(!!step?.inputSampleJson);
  const hasRequest = $derived(!!run?.hasRequest && step?.nodeId === run.triggerNodeId);
  const shownSide = $derived((side === 'input' && !hasInput) || (side === 'request' && !hasRequest) ? 'output' : side);

  function resize(e: PointerEvent) {
    const handle = e.currentTarget as HTMLElement;
    handle.setPointerCapture(e.pointerId);
    const start = e.clientY;
    const from = height;
    const move = (m: PointerEvent) => (height = Math.round(Math.min(window.innerHeight * 0.7, Math.max(140, from + start - m.clientY))));
    const up = () => {
      handle.removeEventListener('pointermove', move);
      localStorage.setItem('reef.logsHeight', String(height));
    };
    handle.addEventListener('pointermove', move);
    handle.addEventListener('pointerup', up, { once: true });
  }
</script>

<section class={['logs', { open }]} aria-label="Logs">
  {#if open}
    <button
      type="button"
      class="grip"
      aria-label="Resize logs"
      {@attach tooltip(() => 'Drag or use the arrow keys')}
      onpointerdown={resize}
      onkeydown={(e) => {
        if (e.key === 'ArrowUp' || e.key === 'ArrowDown') {
          e.preventDefault();
          height = Math.min(window.innerHeight * 0.7, Math.max(140, height + (e.key === 'ArrowUp' ? 24 : -24)));
          localStorage.setItem('reef.logsHeight', String(height));
        }
      }}
    ></button>
  {/if}
  <header>
    {#if run}
      <span class="outcome"><StatusMark kind={statusKind(shownStatus(run))} />{runOutcome(run)}</span>
      <span class="muted" {@attach tooltip(() => formatDateTime(run.startedAt))}>{formatRelative(run.startedAt)}</span>
      {#if pinned}<button type="button" class="btn ghost" onclick={onlatest}>Latest run</button>{/if}
    {:else if live}
      <StatusMark kind="run" label="Running" />
    {/if}
    <button type="button" class="toggle" aria-expanded={open} onclick={() => (open = !open)} {@attach tooltip(() => 'Logs (L)')}>
      {#if open}<ChevronDown size={14} />{:else}<ChevronUp size={14} />{/if}Logs
    </button>
  </header>
  {#if open}
    {#if run?.nodes.length}
      <div class="body">
        <ol aria-label="Steps of this run">
          {#each run.nodes as s (s.id)}
            {const Icon = $derived(stepIcon(iconOf(s.nodeId)))}
            {const delay = $derived(s.iteration > 0 || s.status === 'Running' ? undefined : arrived[s.nodeId])}
            <li class={{ arrived: delay !== undefined }} style:--lap-delay={delay === undefined ? null : `${delay}ms`}>
              <button
                type="button"
                aria-current={s.id === step?.id ? 'true' : undefined}
                onclick={() => {
                  picked = s.id;
                  onselect(s.nodeId);
                }}
              >
                <Icon size={14} strokeWidth={1.75} />
                <span class="name">
                  {titleOf(s.nodeId)}{#if s.iteration > 0}<span class="muted"> pass {s.iteration + 1}</span>{/if}
                </span>
                <span class="state">
                  <span class="final"><StatusMark kind={statusKind(s.status)} label={statusLabel(s.status)} /></span>
                  {#if delay !== undefined}<span class="lap" aria-hidden="true"><StatusMark kind="run" label="Running" /></span>{/if}
                </span>
              </button>
            </li>
          {/each}
        </ol>
        {#if step}
          <div class="detail">
            <div class="bar">
              <strong>{titleOf(step.nodeId)}</strong>
              <span class="muted">{runOutcome(step)}</span>
              <div class="sides" role="group" aria-label="Step data">
                {#if hasRequest}
                  <button type="button" aria-pressed={shownSide === 'request'} onclick={() => (side = 'request')}>
                    {typeOf(step.nodeId) === 'queue' ? 'Message' : 'Request'}
                  </button>
                {/if}
                <button type="button" aria-pressed={shownSide === 'input'} disabled={!hasInput} onclick={() => (side = 'input')}>
                  Input
                </button>
                <button type="button" aria-pressed={shownSide === 'output'} onclick={() => (side = 'output')}>Output</button>
              </div>
            </div>
            {#if step.errorMessage}
              <button
                type="button"
                class={['message', { err: step.status === 'Failed', warn: step.status === 'Warning' }]}
                {@attach tooltip(() => 'Copy')}
                onclick={() => copyText(step.errorMessage ?? '')}
              >
                {step.errorMessage}
              </button>
            {/if}
            {#key `${step.id}:${shownSide}`}
              {#if shownSide === 'request'}
                <RequestView runId={run.id} />
              {:else if shownSide === 'input'}
                <ItemsTable outputs={samples(step, 'input')} empty="No input" fileMode="list" />
              {:else}
                <StepOutput
                  outputs={samples(step)}
                  type={typeOf(step.nodeId)}
                  final={run.status === 'Success' && step.id === lastStep?.id}
                />
              {/if}
            {/key}
          </div>
        {/if}
      </div>
    {:else if !live}
      <p class="none">Run the workflow to see each step here.</p>
    {/if}
  {/if}
</section>

<style>
  .logs {
    position: relative;
    display: flex;
    flex-direction: column;
    height: 100%;
    min-height: 0;
    background: var(--surface);
    border-top: 1px solid var(--line-strong);
  }
  .grip {
    position: absolute;
    top: -3px;
    left: 0;
    right: 0;
    height: 6px;
    padding: 0;
    border: 0;
    background: none;
    cursor: ns-resize;
    z-index: 1;
  }
  .grip:hover,
  .grip:focus-visible {
    background: color-mix(in srgb, var(--accent) 40%, transparent);
    outline: none;
  }
  header {
    display: flex;
    align-items: center;
    gap: 12px;
    height: 36px;
    flex: none;
    padding: 0 8px 0 16px;
    font-size: 13px;
  }
  .toggle {
    margin-left: auto;
    display: inline-flex;
    align-items: center;
    gap: 6px;
    padding: 4px 8px;
    border: 0;
    border-radius: var(--radius);
    background: none;
    color: var(--ink);
    font: inherit;
    font-weight: 600;
    cursor: pointer;
  }
  .outcome {
    display: inline-flex;
    align-items: center;
    gap: 6px;
  }
  .toggle:hover {
    background: var(--hover);
  }
  .body {
    flex: 1;
    display: grid;
    grid-template-columns: 260px minmax(0, 1fr);
    min-height: 0;
    border-top: 1px solid var(--line);
  }
  ol {
    overflow: auto;
    margin: 0;
    padding: 4px 0;
    list-style: none;
    border-right: 1px solid var(--line);
  }
  li button {
    display: grid;
    grid-template-columns: 16px minmax(0, 1fr) auto;
    align-items: center;
    gap: 8px;
    width: 100%;
    padding: 6px 12px;
    border: 0;
    background: none;
    color: var(--ink);
    font: inherit;
    font-size: 13px;
    text-align: left;
    cursor: pointer;
  }
  li button:hover {
    background: var(--hover);
  }
  li button[aria-current='true'] {
    background: color-mix(in srgb, var(--ink) 8%, transparent);
  }
  .name {
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }
  .detail {
    overflow: auto;
    padding: 8px 16px 12px;
    font-size: 13px;
  }
  .bar {
    display: flex;
    align-items: center;
    gap: 12px;
    margin-bottom: 8px;
  }
  .sides {
    display: flex;
    margin-left: auto;
    border: 1px solid var(--line-strong);
    border-radius: var(--radius);
  }
  .sides button {
    padding: 2px 10px;
    border: 0;
    background: none;
    color: var(--soft);
    font: inherit;
    cursor: pointer;
  }
  .sides button[aria-pressed='true'] {
    background: color-mix(in srgb, var(--ink) 8%, transparent);
    color: var(--ink);
  }
  .sides button:disabled {
    color: var(--muted);
    cursor: default;
  }
  .message {
    display: block;
    width: 100%;
    margin: 0 0 8px;
    padding: 8px 10px;
    border: 1px solid var(--line);
    border-radius: var(--radius);
    background: none;
    color: var(--soft);
    font: inherit;
    text-align: left;
    white-space: pre-wrap;
    overflow-wrap: anywhere;
    cursor: copy;
  }
  .message.err {
    border-color: color-mix(in srgb, var(--err) 40%, transparent);
    color: var(--err);
  }
  .message.warn {
    border-color: color-mix(in srgb, var(--warn) 40%, transparent);
    color: var(--warn);
  }
  .state {
    display: grid;
    justify-items: end;
  }
  .state > span {
    grid-area: 1 / 1;
  }
  .lap {
    opacity: 0;
    animation: lap 480ms var(--lap-delay);
  }
  .arrived {
    animation: reveal 120ms var(--lap-delay) backwards;
  }
  .arrived .final {
    animation: reveal 200ms calc(var(--lap-delay) + 280ms) backwards;
  }
  @keyframes lap {
    0%,
    60% {
      opacity: 1;
    }
  }
  @keyframes reveal {
    from {
      opacity: 0;
    }
  }
  .none {
    margin: 0;
    padding: 8px 16px;
    color: var(--muted);
    font-size: 13px;
  }
</style>
