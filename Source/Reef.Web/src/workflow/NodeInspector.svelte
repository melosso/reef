<script lang="ts">
  import { untrack } from 'svelte';
  import { Copy, FlaskConical, Link, Maximize2, Minimize2, Trash2, X } from '@lucide/svelte';
  import StatusMark from '../components/StatusMark.svelte';
  import { api } from '../lib/api';
  import { arrowTabs } from '../lib/arrowTabs';
  import { confirm } from '../lib/confirm.svelte';
  import { formatDateTime, formatDuration } from '../lib/format';
  import { copyText, notify } from '../lib/notify';
  import { panelWidth } from '../lib/panelWidth';
  import { tooltip } from '../lib/tooltip';
  import FieldControl from '../editor/FieldControl.svelte';
  import PairedField from '../editor/PairedField.svelte';
  import { isSet, visible } from '../editor/config';
  import { stepIcon } from '../editor/icons';
  import type { CatalogField, Options } from '../editor/types';
  import type { FieldError } from '../lib/api';
  import type { ItemsSample } from '../models/ItemsSample';
  import type { NodeTestResult } from '../models/NodeTestResult';
  import type { StepTest } from '../models/StepTest';
  import type { WebhookToken } from '../models/WebhookToken';
  import type { Workflow } from '../models/Workflow';
  import type { WorkflowExecution } from '../models/WorkflowExecution';
  import type { WorkflowNode } from '../models/WorkflowNode';
  import type { WorkflowNodeDefinition } from '../models/WorkflowNodeDefinition';
  import PanelGrip from '../components/PanelGrip.svelte';
  import ItemsTable from './ItemsTable.svelte';
  import QueueState from './QueueState.svelte';
  import WebhookRejections from './WebhookRejections.svelte';
  import SmartSyncState from './SmartSyncState.svelte';
  import { lastPass, samples, stepKind } from './graph';
  import { knownResults, printsOf, type Prints } from './stepTests';

  let {
    workflow,
    node,
    def,
    options,
    errors,
    run,
    tests = {},
    ran = null,
    dirty,
    testRequest,
    renameRequest,
    ontest,
    onsplit,
    onchange,
    onversion,
    onrename,
    onremove,
    onclose,
    onnote,
    onresize,
    labelOf,
  }: {
    workflow: Workflow;
    node: WorkflowNode;
    def: WorkflowNodeDefinition;
    options: Options;
    errors: FieldError[];
    run: WorkflowExecution | null;
    tests?: Record<string, StepTest>;
    ran?: Prints | null;
    dirty: boolean;
    testRequest: { id: string; n: number } | null;
    renameRequest: { id: string } | null;
    ontest?: (prints: Prints, results: Record<string, NodeTestResult>) => void;
    onsplit?: (column: string, port: string) => void;
    onchange: (key: string) => void;
    onversion: (version: number, webhookId: string) => void;
    onrename: (name: string) => void;
    onremove: () => void;
    onclose: () => void;
    onnote: (patch: Pick<WorkflowNode, 'note' | 'showNote'>) => void;
    onresize: (width: number | null) => void;
    labelOf: (id: string) => string;
  } = $props();

  const FULL_RUN_ONLY = ['Deliver'];
  const wideStore = panelWidth('reef.inspectorWideWidth');
  let wide = $state(false);
  let aside: HTMLElement;
  // The wide view covers the canvas, so focus must not go there
  $effect(() => {
    if (!wide) return;
    const covered = [...aside.parentElement!.querySelectorAll<HTMLElement>(':scope > .canvas, :scope > .logbar')];
    covered.forEach((el) => (el.inert = true));
    return () => covered.forEach((el) => (el.inert = false));
  });
  let wideWidth = $state(wideStore.load());
  let tab = $state<'settings' | 'input' | 'output'>('settings');
  let renaming = $state(false);
  const test = $derived<StepTest | null>(tests[node.id] ?? null);
  let testing = $state(false);
  let hookUrl = $state<string | null>(null);

  const Icon = $derived(stepIcon(def.icon));
  let added = $state<string[]>([]);
  const recordApi = $derived(options.connections?.find((c) => c.value === node.config.ConnectionId)?.recordApi);
  const byKey = (key?: string | null) => def.fields.find((f) => f.key === key);
  const paired = $derived(def.fields.flatMap((f) => (f.pair ? [f.pair.columnKey, f.pair.modeKey] : [])));
  const shown = $derived(def.fields.filter((f) => !paired.includes(f.key) && (f.pair || visible(f, node.config))).map(connectionField));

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
  const runSettings = $derived(shown.filter((f) => f.runSetting));
  const own = $derived(shown.filter((f) => !f.runSetting));
  const fields = $derived(own.filter((f) => !f.advanced || added.includes(f.key) || hasValue(f) || !!pairError(f)));
  const extra = $derived(own.filter((f) => !fields.includes(f)));
  const passes = $derived(run ? run.nodes.filter((r) => r.nodeId === node.id) : []);
  const latest = $derived(passes.at(-1));
  const output = $derived(test?.outputs ?? samples(latest));
  const input = $derived.by(() => {
    const result: Record<string, ItemsSample> = {};
    const incoming = workflow.edges.filter((e) => e.to === node.id);
    const last = (id: string) => lastPass(run?.nodes ?? [], id);
    // A test or a new step before this one replaces the input of the run
    if (latest?.inputSampleJson && incoming.every((e) => last(e.from) && !tests[e.from])) return samples(latest, 'input');
    for (const edge of incoming) {
      const sample = (tests[edge.from]?.outputs ?? samples(last(edge.from)))[edge.fromPort];
      const source = workflow.nodes.find((n) => n.id === edge.from);
      if (sample) result[`${source?.name || edge.from}${edge.fromPort === 'main' ? '' : ` ${edge.fromPort}`}`] = sample;
    }
    return result;
  });
  const inputColumns = $derived([...new Set(Object.values(input).flatMap((s) => s.columns.map((c) => c.name)))]);
  const testBlocked = $derived(FULL_RUN_ONLY.includes(def.group) ? `${def.label} sends or changes data and runs only in a full run` : null);

  const nodeId = $derived(node.id);
  $effect(() => {
    void nodeId;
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

  function resizeWide(width: number | null) {
    wideWidth = width;
    wideStore.save(width);
  }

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

  const pairError = (field: CatalogField) => errorFor(field.key) ?? (field.pair ? errorFor(field.pair.columnKey) : undefined);

  function hasValue(field: CatalogField) {
    const column = byKey(field.pair?.columnKey);
    return isSet(field, node.config) || (!!column && isSet(column, node.config));
  }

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
    if (
      (def.type === 'command' || def.type === 'ssh') &&
      !(await confirm({
        title: `Test ${def.label}?`,
        message: 'The test runs the real step and can change data.',
        confirm: 'Test step',
      }))
    )
      return;
    testing = true;
    const id = node.id;
    const prints = printsOf(workflow);
    try {
      const rows = Object.values(input).flatMap((s) => s.items);
      const result = await api.post<NodeTestResult>(`/api/workflows${workflow.id ? `/${workflow.id}` : ''}/nodes/${id}/test-draft`, {
        workflow,
        rows,
        ...knownResults(workflow, run, ran, tests),
      });
      ontest?.(prints, { ...result.steps, [id]: result });
      if (result.warning) notify.warning(result.warning, { key: 'node-test' });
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
      notify.success('Webhook URL created. Copy the URL. It is displayed once.', { key: 'webhook-url' });
    } catch (e) {
      notify.fail(e, 'webhook-url');
    }
  }
</script>

<aside
  bind:this={aside}
  class={['inspector', { wide }]}
  style:--wide={wideWidth === null ? null : `${wideWidth}px`}
  aria-label="{def.label} step"
>
  <PanelGrip onresize={wide ? resizeWide : onresize} />
  <div class="ihead">
    <span class="iicon" {@attach tooltip(() => ({ text: def.label, placement: 'bottom-start' }))}><Icon size={16} /></span>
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
          {@attach tooltip(() => ({ text: 'Double-click to rename', placement: 'bottom-start' }))}
          ondblclick={() => (renaming = true)}
          onkeydown={(e) => {
            if (!['F2', 'Enter', ' '].includes(e.key)) return;
            e.preventDefault();
            renaming = true;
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
      {#if def.type === 'queue' && workflow.id}<QueueState workflowId={workflow.id} nodeId={node.id} />{/if}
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
                  ? 'Creates a new URL. The old one stops working'
                  : 'POST JSON to this URL to start the workflow',
            )}
            onclick={createUrl}
          >
            <Link size={14} />{node.config.TokenHash ? 'Replace URL' : 'Create URL'}
          </button>
        </div>
      {/if}
      {#each fields as field (field.pair ? `${node.id}:${field.key}` : field.key === 'Query' && recordApi ? 'RecordQuery' : field.key)}
        {const column = $derived(byKey(field.pair?.columnKey))}
        {#if column}
          <PairedField
            {field}
            {column}
            mode={byKey(field.pair?.modeKey)}
            config={node.config}
            {options}
            error={pairError(field)}
            columns={inputColumns}
            {onchange}
          />
        {:else}
          <FieldControl
            {field}
            config={node.config}
            {options}
            error={errorFor(field.key)}
            columns={inputColumns}
            onchange={() => onchange(field.key)}
          />
        {/if}
      {/each}
      {#if def.inputs.length && fields.length && def.type !== 'code'}
        <p
          class="muted"
          {@attach tooltip(() => 'Text fields and SQL accept values and calculations, like {{ json.price * json.quantity }}')}
        >
          Use a column with {'{{ json.Column }}'}
        </p>
      {/if}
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
      {#if def.type === 'deltasync' && workflow.id}
        {#key node.id}
          <SmartSyncState workflowId={workflow.id} nodeId={node.id} refresh={[run?.status, run?.id, workflow.version]} />
        {/key}
      {/if}
      {#if def.type === 'webhook' && workflow.id}
        <WebhookRejections workflowId={workflow.id} nodeId={node.id} refresh={[run?.id, workflow.version]} />
      {/if}
    </div>
    <div class="fields shared">
      {#if runSettings.length}<h3>Run settings</h3>{/if}
      {#each runSettings as field (field.key)}
        <FieldControl {field} config={node.config} {options} error={errorFor(field.key)} onchange={() => onchange(field.key)} />
      {/each}
      <div class="field">
        <label for="step-note">Note</label>
        <textarea id="step-note" rows="3" value={node.note ?? ''} oninput={(e) => onnote({ note: e.currentTarget.value || null })}
        ></textarea>
      </div>
      <label class="check" for="step-show-note">
        <input
          id="step-show-note"
          type="checkbox"
          role="switch"
          checked={!!node.showNote}
          onchange={(e) => onnote({ showNote: e.currentTarget.checked })}
        />
        <span>Show note on the canvas</span>
      </label>
    </div>
  {/snippet}
  {#snippet inputView()}
    <ItemsTable outputs={input} empty="No input" mappable={wide} />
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
      <ItemsTable outputs={output} empty="No output" {onsplit} />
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
    width: min(max(720px, var(--wide, 1180px)), calc(100% - 48px));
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
  .shared {
    margin-top: 24px;
    padding-top: 18px;
    border-top: 1px solid var(--line);
  }
  .shared h3 {
    font-size: 13px;
    font-weight: 600;
    color: var(--soft);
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
