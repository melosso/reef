<script lang="ts">
  import { untrack } from 'svelte';
  import { Copy, FlaskConical, Link, Maximize2, Minimize2, Trash2, X } from '@lucide/svelte';
  import StatusMark from '../components/StatusMark.svelte';
  import { api } from '../lib/api';
  import { arrowTabs } from '../lib/arrowTabs';
  import { confirm } from '../lib/confirm.svelte';
  import { formatDateTime, formatDuration } from '../lib/format';
  import { copyText, notify } from '../lib/notify';
  import { tooltip } from '../lib/tooltip';
  import FieldControl from '../editor/FieldControl.svelte';
  import { isSet, visible } from '../editor/config';
  import { stepIcon } from '../editor/icons';
  import type { CatalogField, Options } from '../editor/types';
  import type { FieldError } from '../lib/api';
  import type { ItemsSample } from '../models/ItemsSample';
  import type { NodeTestResult } from '../models/NodeTestResult';
  import type { WebhookToken } from '../models/WebhookToken';
  import type { Workflow } from '../models/Workflow';
  import type { WorkflowExecution } from '../models/WorkflowExecution';
  import type { WorkflowNode } from '../models/WorkflowNode';
  import type { WorkflowNodeDefinition } from '../models/WorkflowNodeDefinition';
  import PanelGrip from '../components/PanelGrip.svelte';
  import ItemsTable from './ItemsTable.svelte';
  import { lastPass, outputsOf, portLabel, samples, stepKind } from './graph';

  let {
    workflow,
    node,
    def,
    options,
    errors,
    run,
    dirty,
    testRequest,
    renameRequest,
    onchange,
    onversion,
    onrename,
    onremove,
    onclose,
    onconnect,
    ondisconnect,
    onresize,
    labelOf,
  }: {
    workflow: Workflow;
    node: WorkflowNode;
    def: WorkflowNodeDefinition;
    options: Options;
    errors: FieldError[];
    run: WorkflowExecution | null;
    dirty: boolean;
    testRequest: { id: string; n: number } | null;
    renameRequest: { id: string } | null;
    onchange: (key: string) => void;
    onversion: (version: number, webhookId: string) => void;
    onrename: (name: string) => void;
    onremove: () => void;
    onclose: () => void;
    onconnect: (port: string, target: string) => void;
    ondisconnect: (port: string, target: string) => void;
    onresize: (width: number | null) => void;
    labelOf: (id: string) => string;
  } = $props();

  const FULL_RUN_ONLY = ['Deliver', 'Hooks'];
  let wide = $state(false);
  const nameOf = (id: string) => labelOf(id);
  const ports = $derived(outputsOf(def, node.config));
  const outgoing = $derived(workflow.edges.filter((e) => e.from === node.id));
  const targets = $derived(
    workflow.nodes.filter((n) => n.id !== node.id && n.type !== 'manual' && n.type !== 'schedule' && n.type !== 'webhook'),
  );
  let tab = $state<'settings' | 'input' | 'output'>('settings');
  let renaming = $state(false);
  let test = $state<NodeTestResult | null>(null);
  let testing = $state(false);
  let hookUrl = $state<string | null>(null);

  const Icon = $derived(stepIcon(def.icon));
  let added = $state<string[]>([]);
  const recordApi = $derived(options.connections?.find((c) => c.value === node.config.ConnectionId)?.recordApi);
  const shown = $derived(def.fields.filter((f) => visible(f, node.config)).map(connectionField));

  function connectionField(field: CatalogField): CatalogField {
    if (!recordApi) return field;
    if (node.type === 'query' && field.key === 'Query')
      return {
        ...field,
        label: 'Local SQL query',
        placeholder: 'SELECT * FROM records',
        tooltip: 'Reef downloads the table before applying SQL filters and limits.',
      };
    if (node.type === 'write' && field.key === 'Table')
      return {
        ...field,
        label: 'Table API name',
        tooltip: 'Use the same API name as the connection. Choose Insert new only or Always insert.',
      };
    if (node.type === 'command' && field.key === 'Command')
      return { ...field, tooltip: 'This connection accepts records through a Write step. SQL commands are unavailable.' };
    return field;
  }
  const fields = $derived(shown.filter((f) => !f.advanced || added.includes(f.key) || isSet(f, node.config) || !!errorFor(f.key)));
  const extra = $derived(shown.filter((f) => !fields.includes(f)));
  const passes = $derived(run ? run.nodes.filter((r) => r.nodeId === node.id) : []);
  const latest = $derived(passes.at(-1));
  const output = $derived(test?.outputs ?? samples(latest));
  const input = $derived.by(() => {
    const result: Record<string, ItemsSample> = {};
    if (!run) return result;
    if (latest?.inputSampleJson) return samples(latest, 'input');
    for (const edge of workflow.edges.filter((e) => e.to === node.id)) {
      const sample = samples(lastPass(run.nodes, edge.from))[edge.fromPort];
      const source = workflow.nodes.find((n) => n.id === edge.from);
      if (sample) result[`${source?.name || edge.from}${edge.fromPort === 'main' ? '' : ` ${edge.fromPort}`}`] = sample;
    }
    return result;
  });
  const testBlocked = $derived(
    FULL_RUN_ONLY.includes(def.group)
      ? `${def.label} sends or changes data and runs only in a full run`
      : dirty || !workflow.id
        ? 'Save the workflow to test this step'
        : null,
  );

  const nodeId = $derived(node.id);
  $effect(() => {
    void nodeId;
    test = null;
    hookUrl = null;
    added = [];
  });

  $effect(() => {
    void nodeId;
    if (untrack(() => latest)?.status.match(/Failed|Warning/)) tab = 'output';
  });

  const runLine = $derived(
    latest
      ? [
          formatDateTime(latest.startedAt),
          latest.completedAt ? formatDuration(Date.parse(latest.completedAt) - Date.parse(latest.startedAt)) : '',
          passes.length > 1 ? `${passes.length} passes` : '',
        ]
          .filter(Boolean)
          .join(' · ')
      : '',
  );
  const stale = $derived(!!run && (dirty || (workflow.version ?? 0) > run.workflowVersion));
  const warning = $derived(latest?.status === 'Warning' ? latest.errorMessage : null);
  const failure = $derived(latest?.status === 'Failed' ? (latest.errorMessage ?? 'Failed') : null);

  function rename(input: HTMLInputElement) {
    if (!renaming) return;
    renaming = false;
    if (input.value !== (node.name ?? '')) onrename(input.value);
  }

  function autofocus(input: HTMLInputElement) {
    input.focus();
    input.select();
  }

  const errorFor = (key: string) => errors.find((e) => e.nodeId === node.id && e.field === key)?.message;

  let handled = 0;
  $effect(() => {
    if (renameRequest?.id === node.id) renaming = true;
  });

  $effect(() => {
    const request = testRequest;
    if (!request || request.n === handled || request.id !== node.id) return;
    handled = request.n;
    untrack(() => {
      if (testBlocked) notify.warning(testBlocked, { key: 'node-test' });
      else if (!testing) runTest();
    });
  });

  async function runTest() {
    testing = true;
    try {
      const rows = Object.values(input).flatMap((s) => s.items);
      test = await api.post<NodeTestResult>(`/api/workflows/${workflow.id}/nodes/${node.id}/test`, rows);
      if (test.warning) notify.warning(test.warning, { key: 'node-test' });
    } catch (e) {
      notify.fail(e, 'node-test');
    } finally {
      testing = false;
    }
  }

  async function createUrl() {
    if (
      node.config.TokenHash &&
      !(await confirm({
        title: 'Replace webhook URL?',
        message: 'This will revoke the current webhook URL. Any workflows or services calling it will fail with a 404.',
        confirm: 'Replace URL',
        danger: true,
      }))
    )
      return;
    const id = node.id;
    try {
      const created = await api.post<WebhookToken>(`/api/workflows/${workflow.id}/webhooks/${id}/token?version=${workflow.version}`);
      onversion(created.version, id);
      hookUrl = `${location.origin}${created.url}`;
      notify.success('Webhook URL created. Copy it now, it is shown once.', { key: 'webhook-url' });
    } catch (e) {
      notify.fail(e, 'webhook-url');
    }
  }
</script>

<aside class={['inspector', { wide }]} aria-label="{def.label} step">
  {#if !wide}<PanelGrip {onresize} />{/if}
  <div class="ihead">
    <span class="iicon"><Icon size={16} /></span>
    {#if renaming}
      <input
        class="rename"
        aria-label="Step name"
        value={node.name ?? ''}
        placeholder={def.label}
        {@attach autofocus}
        onblur={(e) => rename(e.currentTarget)}
        onkeydown={(e) => {
          if (e.key === 'Enter') rename(e.currentTarget);
          else if (e.key === 'Escape') {
            e.stopPropagation();
            renaming = false;
          }
        }}
      />
    {:else}
      <h2>
        <span
          role="button"
          tabindex="0"
          aria-keyshortcuts="F2"
          {@attach tooltip(() => ({ text: `${def.tooltip}. Double-click to rename`, placement: 'bottom-start' }))}
          ondblclick={() => (renaming = true)}
          onkeydown={(e) => {
            if (e.key === 'F2') renaming = true;
          }}
        >
          {labelOf(node.id)}
        </span>
      </h2>
    {/if}
    <button
      type="button"
      class="btn ghost icon"
      aria-label="Delete {labelOf(node.id)}"
      {@attach tooltip(() => 'Delete step')}
      onclick={onremove}
    >
      <Trash2 size={15} />
    </button>
    <button
      type="button"
      class="btn ghost icon"
      aria-label={wide ? 'Show tabs' : 'Show input, settings and output side by side'}
      {@attach tooltip(() => (wide ? 'Show tabs' : 'Input, settings and output side by side'))}
      onclick={() => (wide = !wide)}
    >
      {#if wide}<Minimize2 size={15} />{:else}<Maximize2 size={15} />{/if}
    </button>
    <button type="button" class="btn ghost icon" aria-label="Close panel" onclick={onclose}><X size={15} /></button>
  </div>
  {#snippet settingsView()}
    <div class="fields">
      {#each fields as field (field.key === 'Query' && recordApi ? 'RecordQuery' : field.key)}
        <FieldControl {field} config={node.config} {options} error={errorFor(field.key)} onchange={() => onchange(field.key)} />
      {/each}
      {#if extra.length}
        <select
          aria-label="Add option"
          value=""
          onchange={(e) => {
            if (e.currentTarget.value) added = [...added, e.currentTarget.value];
            e.currentTarget.value = '';
          }}
        >
          <option value="">Add option</option>
          {#each extra as field (field.key)}<option value={field.key}>{field.label}</option>{/each}
        </select>
      {/if}
      {#if def.type === 'webhook'}
        <div class="field">
          <span class="label">Webhook URL</span>
          {#if hookUrl}
            <div class="url">
              <code>{hookUrl}</code>
              <button
                type="button"
                class="btn ghost icon"
                aria-label="Copy URL"
                {@attach tooltip(() => 'Copy')}
                onclick={() => copyText(hookUrl!)}
              >
                <Copy size={14} />
              </button>
            </div>
          {/if}
          <button
            type="button"
            class="btn"
            disabled={!workflow.id || dirty}
            {@attach tooltip(() =>
              !workflow.id || dirty
                ? 'Save the workflow first'
                : node.config.TokenHash
                  ? 'Replaces the current URL. Callers of the old URL get 404.'
                  : 'POST JSON to this URL to start the workflow',
            )}
            onclick={createUrl}
          >
            <Link size={14} />{node.config.TokenHash ? 'Replace URL' : 'Create URL'}
          </button>
        </div>
      {/if}
      {#if ports.length}
        <div class="field">
          {#each outgoing as edge (edge.fromPort + edge.to)}
            <div class="link-row">
              <span>{ports.length > 1 ? `${portLabel(edge.fromPort)}: ` : ''}{nameOf(edge.to)}</span>
              <button
                type="button"
                class="btn ghost icon"
                aria-label="Remove connection to {nameOf(edge.to)}"
                {@attach tooltip(() => 'Remove connection')}
                onclick={() => ondisconnect(edge.fromPort, edge.to)}
              >
                <X size={14} />
              </button>
            </div>
          {/each}
          {#each ports as port (port)}
            <select
              aria-label="Connect {portLabel(port)} to a step"
              value=""
              onchange={(e) => {
                if (e.currentTarget.value) onconnect(port, e.currentTarget.value);
                e.currentTarget.value = '';
              }}
            >
              <option value="">{ports.length > 1 ? `Connect ${portLabel(port)} to` : 'Connect to'}</option>
              {#each targets.filter((t) => !outgoing.some((o) => o.fromPort === port && o.to === t.id)) as t (t.id)}
                <option value={t.id}>{labelOf(t.id)}</option>
              {/each}
            </select>
          {/each}
        </div>
      {/if}
    </div>
  {/snippet}
  {#snippet inputView()}
    <ItemsTable outputs={input} empty="No input" />
  {/snippet}
  {#snippet outputView()}
    <div class="testbar">
      {#if latest && !test}
        <span class={['muted run', { stale }]} {@attach tooltip(() => (stale ? 'From the run before your changes' : latest.status))}>
          <StatusMark kind={stepKind(latest.status)} />{runLine}
        </span>
      {:else}<span></span>{/if}
      {#if def.inputs.length}
        <button
          type="button"
          class="btn"
          aria-busy={testing}
          disabled={!!testBlocked || testing}
          {@attach tooltip(() => testBlocked ?? 'Run this step with current input')}
          onclick={runTest}
        >
          <FlaskConical size={14} />Test step
        </button>
      {/if}
    </div>
    {#if failure && !test}
      <pre class="error">{failure}</pre>
    {:else}
      {#if warning && !test}<pre class="error warn">{warning}</pre>{/if}
      <ItemsTable outputs={output} empty="No output" />
    {/if}
  {/snippet}
  {#if wide}
    <div class={['trio', { trigger: !def.inputs.length }]}>
      {#if def.inputs.length}
        <section aria-label="Input">
          <h3>Input</h3>
          {@render inputView()}
        </section>
      {/if}
      <section aria-label="Settings">
        <h3>Settings</h3>
        {@render settingsView()}
      </section>
      <section aria-label="Output">
        <h3>Output</h3>
        {@render outputView()}
      </section>
    </div>
  {:else}
    <div class="tabs" role="tablist" aria-label="Step" {@attach arrowTabs}>
      <button
        type="button"
        role="tab"
        aria-selected={tab === 'settings'}
        aria-controls="inspector-panel"
        {@attach tooltip(
          () =>
            'Text fields accept {{ }} expressions: json.Column for the current row, node.stepid.first for an earlier step, run_index for the pass',
        )}
        onclick={() => (tab = 'settings')}
      >
        Settings
      </button>
      {#if def.inputs.length}
        <button type="button" role="tab" aria-selected={tab === 'input'} aria-controls="inspector-panel" onclick={() => (tab = 'input')}>
          Input
        </button>
      {/if}
      <button type="button" role="tab" aria-selected={tab === 'output'} aria-controls="inspector-panel" onclick={() => (tab = 'output')}>
        Output
      </button>
    </div>
    <div class="ibody" role="tabpanel" id="inspector-panel">
      {#if tab === 'settings'}{@render settingsView()}
      {:else if tab === 'input' && def.inputs.length}{@render inputView()}
      {:else}{@render outputView()}{/if}
    </div>
  {/if}
</aside>

<style>
  .inspector.wide {
    width: min(1180px, calc(100vw - 120px));
  }
  .trio {
    flex: 1;
    min-height: 0;
    display: grid;
    grid-template-columns: 1fr 1fr 1fr;
    border-top: 1px solid var(--line);
  }
  .trio.trigger {
    grid-template-columns: 1fr 1fr;
  }
  .trio section {
    min-width: 0;
    overflow: auto;
    padding: 14px 18px 24px;
    border-right: 1px solid var(--line);
  }
  .trio section:last-child {
    border-right: 0;
  }
  .trio h3 {
    margin: 0 0 12px;
    font-size: 13px;
    font-weight: 600;
    color: var(--soft);
  }
  .link-row {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
  }
  .inspector {
    position: absolute;
    top: 0;
    right: 0;
    bottom: 0;
    width: var(--inspector);
    display: flex;
    flex-direction: column;
    background: var(--surface);
    border-left: 1px solid var(--line-strong);
    box-shadow: -8px 0 24px var(--shadow);
    z-index: 5;
  }
  .ihead {
    display: flex;
    align-items: center;
    gap: 10px;
    padding: 16px 20px 12px;
  }
  .ihead h2 {
    flex: 1;
    min-width: 0;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }
  .ihead h2 span {
    cursor: text;
  }
  .rename {
    flex: 1;
    min-width: 0;
    font: inherit;
    font-size: 16px;
    font-weight: 600;
  }
  .stale {
    opacity: 0.6;
  }
  .run {
    display: inline-flex;
    align-items: center;
    gap: 6px;
  }
  .iicon {
    display: inline-flex;
    color: var(--accent);
  }
  .tabs {
    padding: 0 20px;
  }
  .ibody {
    flex: 1;
    overflow: auto;
    padding: 18px 20px 24px;
  }
  .testbar {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 12px;
    margin-bottom: 12px;
  }
  .testbar span {
    min-width: 0;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }
  .url {
    display: flex;
    align-items: center;
    gap: 6px;
    margin-bottom: 8px;
  }
  .url code {
    flex: 1;
    min-width: 0;
    overflow-wrap: anywhere;
    font-size: 12px;
  }
  .error {
    margin: 0 0 16px;
    padding: 10px 12px;
    border: 1px solid var(--err);
    border-radius: var(--radius);
    font-family: var(--font);
    font-size: 13px;
    white-space: pre-wrap;
    color: var(--err);
  }
  .error.warn {
    border-color: var(--warn);
    color: var(--warn);
  }
</style>
