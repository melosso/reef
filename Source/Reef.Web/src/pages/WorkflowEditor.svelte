<script lang="ts">
  import { onDestroy, onMount, untrack } from 'svelte';
  import {
    Background,
    BackgroundVariant,
    Panel,
    SvelteFlow,
    SelectionMode,
    type Connection,
    type Edge,
    type Node,
    type OnConnectEnd,
    type XYPosition,
  } from '@xyflow/svelte';
  import { Copy, RotateCcw, Settings2, Trash2 } from '@lucide/svelte';
  import Page from '../components/Page.svelte';
  import RetryLoad from '../components/RetryLoad.svelte';
  import { api, ApiError, type FieldError } from '../lib/api';
  import { confirm } from '../lib/confirm.svelte';
  import { connection } from '../lib/connectivity.svelte';
  import { formatMoment, formatNumber } from '../lib/format';
  import { copyText, notify } from '../lib/notify';
  import { match, navigate, route, setLeaveGuard, setQuery } from '../lib/router.svelte';
  import { forget, remember } from '../lib/recent.svelte';
  import { isRunning, refreshRuns, runs, stopRun, trackRun } from '../lib/runs.svelte';
  import { runOutcome } from '../lib/runOutcome';
  import { tooltip } from '../lib/tooltip';
  import { runWorkflow } from '../lib/workflows';
  import { defaultsFor, selectSecret, getPath, textOf, visible } from '../editor/config';
  import { loadOptions } from '../editor/options';
  import type { Options } from '../editor/types';
  import type { Workflow } from '../models/Workflow';
  import type { WorkflowCatalog } from '../models/WorkflowCatalog';
  import type { WorkflowExecution } from '../models/WorkflowExecution';
  import type { WorkflowEdge } from '../models/WorkflowEdge';
  import type { StepTest } from '../models/StepTest';
  import type { WorkflowNode } from '../models/WorkflowNode';
  import type { StepLink } from '../models/StepLink';
  import type { SetupStep } from '../models/SetupStep';
  import type { WorkflowNodeDefinition } from '../models/WorkflowNodeDefinition';
  import ContextMenu from '../components/ContextMenu.svelte';
  import type { MenuItem } from '../models/MenuItem';
  import type { WorkflowClip } from '../models/WorkflowClip';
  import { fromAction } from 'svelte/attachments';
  import { rightClick } from '../workflow/rightClick';
  import ActiveSwitch from '../workflow/ActiveSwitch.svelte';
  import { printsOf, withTest, type Prints } from '../workflow/stepTests';
  import NodeInspector from '../workflow/NodeInspector.svelte';
  import SetupPanel from '../workflow/SetupPanel.svelte';
  import { fitInspector, loadInspectorWidth, saveInspectorWidth } from '../workflow/inspectorWidth';
  import McpSwitch from '../workflow/McpSwitch.svelte';
  import { isAdmin } from '../lib/session.svelte';
  import WorkflowEdgeLine from '../workflow/WorkflowEdgeLine.svelte';
  import WorkflowNodeCard from '../workflow/WorkflowNodeCard.svelte';
  import WorkflowToolbar from '../workflow/WorkflowToolbar.svelte';
  import RunList from '../workflow/RunList.svelte';
  import RunLogs from '../workflow/RunLogs.svelte';
  import StickyNote from '../workflow/StickyNote.svelte';
  import { executionReport } from '../workflow/executionReport';
  import { clipOf, pasteClip, readClip } from '../workflow/clipboard';
  import {
    arrivals,
    carriedRows,
    History,
    LAPS_MS,
    lastPass,
    nextId,
    isTool,
    openEnd,
    outputsOf,
    PALETTE_ID,
    rowsLabel,
    samples,
    stepKind,
    stepTitle,
    portsHeight,
    tidy,
  } from '../workflow/graph';

  const params = $derived(match('/workflows/:id', route.path) ?? {});
  const isNew = $derived(params.id === 'new');
  const CARD_WIDTH = 220;
  const GAP = 80;
  const nodeTypes = { card: WorkflowNodeCard, note: StickyNote };
  const edgeTypes = { line: WorkflowEdgeLine };

  let catalog = $state<WorkflowNodeDefinition[]>([]);
  let doc = $state<Workflow | null>(null);
  let options = $state<Options>({});
  let run = $state<WorkflowExecution | null>(null);
  let selected = $state<string | null>(null);
  let selectedEdge = $state<string | null>(null);
  let panel = $state<'closed' | 'node' | 'setup'>('closed');
  let settings = $state<HTMLElement>();
  let dirty = $state(false);
  let saving = $state(false);
  let switching = $state(false);
  let running = $state(false);
  let errors = $state<FieldError[]>([]);
  let issues = $state<FieldError[] | null>(null);
  let zoom = $state(1);
  let insertAt = $state<string | null>(null);
  let pickNext: string[] = [];
  let pointer: { x: number; y: number } | null = null;
  let appendFrom = $state<{ node: string; port: string } | null>(null);
  let selectedNote = $state<string | null>(null);
  let tests = $state.raw<Record<string, StepTest>>({});
  let ranSteps = $state.raw<{ id: string; prints: Prints } | null>(null);
  let testRequest = $state<{ id: string; n: number } | null>(null);
  let renameRequest = $state<{ id: string } | null>(null);
  let addAt: XYPosition | null = null;
  let menu = $state<ReturnType<typeof ContextMenu>>();
  let logsOpen = $state(false);
  const view = $derived(route.query.get('view') === 'executions' ? 'executions' : 'editor');
  const pinnedRun = $derived(route.query.get('run'));
  const readonly = $derived(view === 'executions');
  let logsHeight = $state(Number(localStorage.getItem('reef.logsHeight')) || 300);
  let editorWidth = $state(0);
  let chosenWidth = $state(loadInspectorWidth());
  const inspectorWidth = $derived(chosenWidth === null ? null : fitInspector(chosenWidth, editorWidth));
  let runsReload = $state(0);
  $effect(() => {
    if (readonly) untrack(() => panel !== 'closed' && (panel = 'closed'));
  });
  // the canvas shrinks with the logs and run list, keep the run in view
  $effect(() => {
    void [readonly, logsOpen, run?.id];
    if (readonly) setTimeout(() => fit?.(), 60);
  });
  let nodes = $state.raw<Node[]>([]);
  let edges = $state.raw<Edge[]>([]);
  let toFlow: ((p: XYPosition) => XYPosition) | null = null;
  let reveal: ((id: string, panel: number) => void) | null = null;
  let fit: (() => void) | null = null;
  const history = new History();
  let baseline = '';
  let savedJson = '';
  let blankJson = '';
  let failed = $state(false);
  let revision = $state(0);

  const definition = (type: string) => catalog.find((d) => d.type === type);
  const titleOf = (node: WorkflowNode) => stepTitle(doc!, node, definition(node.type)?.label ?? node.type);
  const selectedNode = $derived(doc?.nodes.find((n) => n.id === selected) ?? null);
  const links = $derived.by<StepLink[]>(() => {
    const from = appendFrom;
    if (!doc || !from) return [];
    return doc.nodes
      .filter((n) => n.id !== from.node && definition(n.type)?.inputs.length)
      .map((n) => ({
        id: n.id,
        name: titleOf(n),
        icon: definition(n.type)!.icon,
        connected: doc!.edges.some((e) => e.from === from.node && e.fromPort === from.port && e.to === n.id),
      }));
  });
  const setupSteps = $derived(
    (doc?.nodes ?? [])
      .filter((n) => !n.disabled)
      .map((n) => ({
        id: n.id,
        name: titleOf(n),
        icon: definition(n.type)?.icon ?? '',
        issues: (issues ?? []).filter((e) => e.nodeId === n.id),
      })),
  );
  const generalIssues = $derived((issues ?? []).filter((e) => !setupSteps.some((s) => s.id === e.nodeId)));
  const selectedDef = $derived(selectedNode ? definition(selectedNode.type) : undefined);
  const name = $derived(doc?.name || 'Untitled workflow');
  const edgeId = (e: { from: string; fromPort: string; to: string; toPort: string }) => `${e.from}:${e.fromPort}>${e.to}:${e.toPort}`;

  const untouched = () => !!blankJson && JSON.stringify(doc) === blankJson;

  onMount(() => {
    load();
    const beforeUnload = (e: BeforeUnloadEvent) => {
      if (dirty && !untouched()) e.preventDefault();
    };
    const refreshOptions = () => loadOptions().then((o) => (options = o));
    window.addEventListener('beforeunload', beforeUnload);
    window.addEventListener('focus', refreshOptions);
    return () => {
      window.removeEventListener('beforeunload', beforeUnload);
      window.removeEventListener('focus', refreshOptions);
      setLeaveGuard(null);
    };
  });

  $effect(() => {
    setLeaveGuard(
      dirty
        ? () =>
            untouched() ||
            confirm({
              title: 'Leave without saving?',
              message: 'Unsaved changes to this workflow are discarded.',
              confirm: 'Leave',
              danger: true,
            })
        : null,
    );
  });

  async function load() {
    try {
      const [cat, loaded, opts] = await Promise.all([
        api.get<WorkflowCatalog>('/api/workflows/catalog'),
        isNew ? Promise.resolve(blank()) : api.get<Workflow>(`/api/workflows/${params.id}`),
        loadOptions(),
      ]);
      catalog = cat.nodes;
      options = opts;
      loaded.nodes.forEach((n) => (n.config ??= {}));
      doc = loaded;
      tests = {};
      baseline = JSON.stringify(doc);
      savedJson = baseline;
      failed = false;
      if (isNew) {
        savedJson = '';
        blankJson = baseline;
        dirty = true;
      } else {
        remember({ id: doc.id!, name: doc.name });
        await loadRun();
      }
    } catch (e) {
      failed = !doc;
      notify.fail(e, 'workflow-load');
    }
  }

  function blank(): Workflow {
    return { name: '', active: false, maxPasses: 1000, nodes: [{ id: 'manual1', type: 'manual', x: 0, y: 160, config: {} }], edges: [] };
  }

  async function loadRun() {
    if (!doc?.id) return;
    const pinned = route.query.get('run');
    const picked = pinned ? await api.get<WorkflowExecution>(`/api/workflow-executions/${pinned}`).catch(() => null) : null;
    if (picked?.workflowId === doc.id) {
      run = picked;
      const failed = picked.nodes.find((n) => n.status === 'Failed');
      if (failed && doc.nodes.some((n) => n.id === failed.nodeId)) {
        if (view === 'executions') selected = failed.nodeId;
        else select(failed.nodeId);
      }
      return;
    }
    if (pinned) setQuery('run', null);
    const list = await api.get<WorkflowExecution[]>(`/api/workflows/${doc.id}/executions`).catch(() => []);
    const last = list[0] ? await api.get<WorkflowExecution>(`/api/workflow-executions/${list[0].id}`).catch(() => null) : null;
    if (!live) run = last;
  }

  $effect(() => {
    void pinnedRun;
    if (untrack(() => doc?.id)) untrack(loadRun).then(() => revision++);
  });

  const FOLLOW_MS = 250;
  const live = $derived(!!doc?.id && isRunning(doc.id));
  const progress = (r: WorkflowExecution | null) => r && [r.id, r.status, ...r.nodes.map((n) => n.id + n.status)].join();
  let followed = false;
  let previous: string | null = null;
  let watching = false;
  let closed = false;
  onDestroy(() => (closed = true));
  let settled: ReturnType<typeof setTimeout>;
  let arrived = $state.raw<Record<string, number>>({});
  const trace = $state<{ node: string | null }>({ node: null });

  function show(next: WorkflowExecution) {
    if (watching && next.id !== previous) {
      arrived = { ...arrivals(run?.id === next.id ? run.nodes : [], next.nodes), ...arrived };
      // a panel opened later must not replay the laps
      clearTimeout(settled);
      settled = setTimeout(() => (arrived = {}), LAPS_MS);
    }
    if (!live || next.completedAt) watching = false;
    run = next;
  }

  async function follow() {
    const id = doc?.id;
    if (!id) return;
    await refreshRuns();
    const latest = runs.latest[id];
    if (closed || !latest || (pinnedRun && pinnedRun !== latest.id)) return;
    if (live && latest.id === previous) return;
    const next = await api.get<WorkflowExecution>(`/api/workflow-executions/${latest.id}`);
    // a slow answer never puts an ended run back to running
    if (closed || doc?.id !== id || (run?.id === next.id && run.completedAt && !next.completedAt)) return;
    if (progress(next) !== progress(run)) show(next);
  }

  $effect(() => {
    if (!live) {
      if (followed) untrack(follow).catch(() => {});
      followed = false;
      return;
    }
    followed = true;
    untrack(() => {
      if (!doc?.id || !runs.started.includes(doc.id)) return;
      previous = run?.id ?? null;
      run = null;
      arrived = {};
      watching = true;
      if (pinnedRun) setQuery('run', null);
    });
    let timer: ReturnType<typeof setTimeout>;
    let stopped = false;
    const tick = () =>
      follow()
        .catch(() => {})
        .finally(() => {
          if (!stopped) timer = setTimeout(tick, FOLLOW_MS);
        });
    untrack(tick);
    return () => {
      stopped = true;
      clearTimeout(timer);
    };
  });

  // Webhooks and queues can finish a run between two polls
  // The id alone, because every poll replaces the list of runs
  const latestId = $derived(doc?.id && runs.latest[doc.id]?.id);
  $effect(() => {
    if (latestId && !live) untrack(follow).catch(() => {});
  });

  async function showLatest() {
    setQuery('run', null);
    await loadRun();
    revision++;
  }

  const columnNames = (rows: unknown, key: string) =>
    Array.isArray(rows)
      ? rows
          .map((row: Record<string, unknown>) => textOf(row[key]))
          .filter(Boolean)
          .join(', ')
      : '';

  function summary(node: WorkflowNode, def: WorkflowNodeDefinition): string {
    if (node.type === 'manual') return '';
    if (node.type === 'webhook') return node.config.TokenHash ? 'Webhook URL is set' : 'No webhook URL yet';
    if (node.type === 'queue' || node.type === 'publish') return textOf(node.config.Queue);
    if (node.type === 'agent') return textOf(node.config.Model);
    if (node.type === 'set') return columnNames(node.config.Fields, 'name');
    if (node.type === 'sort') return columnNames(node.config.Columns, 'column');
    if (node.type === 'schedule')
      return textOf(node.config.Repeat) === 'Interval'
        ? `Every ${textOf(node.config.EveryMinutes)} min`
        : `Cron ${textOf(node.config.Cron)}`;
    const shown = def.fields.filter((f) => visible(f, node.config));
    const code = shown.find((f) => f.kind === 'code' && textOf(getPath(node.config, f.key)).trim());
    const first = code ?? shown.find((f) => f.kind === 'select' || f.kind === 'code' || f.required);
    if (!first) return '';
    const value = getPath(node.config, first.key);
    const choices = first.optionsSource ? options[first.optionsSource] : first.options;
    const picked = choices?.find((o) => textOf(o.value) === textOf(value));
    if (picked) return picked.label;
    if (Array.isArray(value)) return value.length ? `${value.length} ${first.label.toLowerCase()}` : '';
    if (value === undefined || value === null || value === '' || first.optionsSource) return '';
    const text = textOf(value).split('\n')[0];
    return first.kind === 'code' ? text : `${first.label} ${text}`;
  }

  $effect(() => {
    void revision;
    if (!doc || !catalog.length) return;
    const invalid = new Set(errors.map((e) => e.nodeId).filter(Boolean));
    const measured = new Map(untrack(() => nodes).map((n) => [n.id, n.measured]));
    const picked = new Set([
      ...untrack(() => nodes)
        .filter((n) => n.selected)
        .map((n) => n.id),
      ...pickNext,
    ]);
    pickNext = [];
    const stale = !!run && (dirty || (doc.version ?? 0) > run.workflowVersion);
    const notes = (doc.notes ?? []).map((note) => ({
      id: note.id,
      type: 'note',
      position: { x: note.x, y: note.y },
      width: note.width,
      height: note.height,
      zIndex: -1,
      selected: note.id === selectedNote || picked.has(note.id),
      deletable: false,
      data: {
        text: note.text,
        readonly,
        onedit: (text: string) => {
          note.text = text;
          changed(`${note.id}:text`);
        },
        onresize: (size: { x: number; y: number; width: number; height: number }) => {
          Object.assign(note, size);
          changed();
        },
        onremove: () => removeNote(note.id),
      },
    }));
    const cards = doc.nodes.map((n) => {
      const def = definition(n.type);
      const pass = run ? lastPass(run.nodes, n.id) : undefined;
      const count = run?.nodes.filter((r) => r.nodeId === n.id).length ?? 0;
      return {
        id: n.id,
        type: 'card',
        position: { x: n.x, y: n.y },
        measured: measured.get(n.id),
        selected: n.id === selected || picked.has(n.id),
        deletable: false,
        data: {
          label: def?.label ?? n.type,
          name: titleOf(n),
          named: !!n.name,
          icon: def?.icon ?? '',
          summary: def ? summary(n, def) : 'Unknown step type',
          inputs: def?.inputs ?? [],
          outputs: def && !(isTool(doc!, n.id) && !doc!.edges.some((e) => e.from === n.id)) ? outputsOf(def, n.config) : [],
          invalid: invalid.has(n.id) || !def,
          trigger: def?.group === 'Triggers',
          webhook: n.type === 'webhook',
          busy: running || live || saving,
          status: pass ? stepKind(pass.status) : null,
          result: pass
            ? pass.status === 'Failed' || pass.status === 'Warning'
              ? (pass.errorMessage ?? pass.status).split('\n')[0]
              : def?.group === 'Triggers'
                ? ''
                : pass.status === 'Skipped' || pass.status === 'Running' || pass.status === 'Waiting'
                  ? pass.status
                  : `${rowsLabel(pass)}${count > 1 ? `, ${count} passes` : ''}`
            : '',
          error: pass?.errorMessage ?? null,
          arrived: pass ? arrived[n.id] : undefined,
          stale: !!pass && stale,
          disabled: !!n.disabled,
          open: readonly
            ? []
            : def
              ? outputsOf(def, n.config).filter((p) => !doc!.edges.some((e) => e.from === n.id && e.fromPort === p))
              : [],
          canRun: !!def?.inputs.length,
          readonly,
          note: n.showNote ? (n.note ?? '') : '',
          run: () => runStep(n.id),
          start: () => (n.type === 'webhook' ? select(n.id) : runNow(n.id)),
          toggle: () => toggleNodes([n.id]),
          duplicate: () => duplicate(n.id),
          remove: () => removeNode(n.id),
          append: (port: string) => openAppend(n.id, port),
        },
      };
    });
    nodes = [...notes, ...cards];
    edges = doc.edges.map((e) => ({
      id: edgeId(e),
      type: 'line',
      animated: !!run && lastPass(run.nodes, e.to)?.status === 'Running',
      source: e.from,
      sourceHandle: e.fromPort,
      target: e.to,
      targetHandle: e.toPort,
      selected: edgeId(e) === selectedEdge,
      data: {
        insert: openInsert,
        remove: removeEdge,
        readonly,
        rows: stale ? '' : edgeRows(e),
        trace,
        arrived: run && e.to in arrived && carriedRows(run.nodes, e, fromTrigger(e)) ? arrived[e.to] : undefined,
      },
    }));
  });

  const fromTrigger = (e: WorkflowEdge) => definition(doc?.nodes.find((n) => n.id === e.from)?.type ?? '')?.group === 'Triggers';

  function edgeRows(e: WorkflowEdge): string {
    if (!run || fromTrigger(e)) return '';
    const total = samples(lastPass(run.nodes, e.from))[e.fromPort]?.total;
    return total === undefined ? '' : `${formatNumber(total)} ${total === 1 ? 'row' : 'rows'}`;
  }

  async function retryRun() {
    if (!run) return;
    const id = run.id;
    try {
      const next = await trackRun(run.workflowId, () => api.post<WorkflowExecution>(`/api/workflow-executions/${id}/retry`));
      runsReload++;
      setQuery('run', next.id);
    } catch (e) {
      notify.fail(e, 'workflow-run');
    }
  }

  async function stopLatest() {
    const latest = runs.latest[doc?.id ?? ''];
    if (latest?.status === 'Running') await stopRun(latest.id).catch((e) => notify.fail(e, 'workflow-run'));
  }

  async function deleteRun() {
    if (!run) return;
    const ok = await confirm({ title: 'Delete this run?', message: 'Its step results are deleted too.', confirm: 'Delete', danger: true });
    if (!ok) return;
    try {
      await api.del(`/api/workflow-executions/${run.id}`);
      runsReload++;
      setQuery('run', null);
    } catch (e) {
      notify.fail(e, 'workflow-run');
    }
  }

  // The saved steps match the run until the next save
  $effect(() => {
    if (!run || !doc || run.workflowVersion !== doc.version) return;
    const { id } = run;
    untrack(() => {
      if (savedJson && ranSteps?.id !== id) ranSteps = { id, prints: printsOf(JSON.parse(savedJson)) };
    });
  });

  // A new step can reuse the id of a deleted one
  function pruneTests() {
    tests = Object.fromEntries(Object.entries(tests).filter(([id]) => doc?.nodes.some((n) => n.id === id)));
  }

  function changed(key: string | null = null) {
    if (!doc) return;
    history.record(baseline, key);
    baseline = JSON.stringify(doc);
    pruneTests();
    dirty = true;
    revision++;
    recheck();
  }

  const CHECK_MS = 400;
  let checkTimer: ReturnType<typeof setTimeout>;
  let checkCount = 0;

  async function check() {
    clearTimeout(checkTimer);
    if (!doc) return;
    const current = ++checkCount;
    try {
      const found = await api.post<FieldError[]>(doc.id ? `/api/workflows/${doc.id}/check` : '/api/workflows/check', doc);
      if (current === checkCount) issues = found;
    } catch (e) {
      notify.fail(e, 'workflow-check');
    }
  }

  // Keeps the panel and the count on the button current once a check ran
  function recheck() {
    clearTimeout(checkTimer);
    if (panel === 'setup' || issues?.length) checkTimer = setTimeout(check, CHECK_MS);
  }

  function resizePanel(width: number | null) {
    chosenWidth = width === null ? null : fitInspector(width, editorWidth);
    saveInspectorWidth(chosenWidth);
  }

  function toggleSetup() {
    if (panel === 'setup') return close();
    close();
    panel = 'setup';
    revision++;
    check();
  }

  function openIssue(step: SetupStep) {
    errors = [...errors.filter((e) => e.nodeId !== step.id), ...step.issues];
    select(step.id);
    revision++;
  }

  function restore(snapshot: string | null) {
    if (!snapshot) return;
    doc = { ...(JSON.parse(snapshot) as Workflow), active: doc?.active ?? false, version: doc?.version };
    baseline = JSON.stringify(doc);
    dirty = baseline !== savedJson;
    pruneTests();
    if (selected && !doc.nodes.some((n) => n.id === selected)) close();
    revision++;
    recheck();
  }

  const undo = () => doc && restore(history.undo(JSON.stringify(doc)));
  const redo = () => doc && restore(history.redo(JSON.stringify(doc)));

  function select(id: string | null) {
    renameRequest = null;
    selected = id;
    selectedNote = null;
    selectedEdge = null;
    panel = id ? 'node' : 'closed';
    if (id) reveal?.(id, inspectorWidth ?? parseInt(getComputedStyle(document.documentElement).getPropertyValue('--inspector')));
  }

  function close() {
    selected = null;
    panel = 'closed';
  }

  function addNode(type: string, at?: XYPosition, config: Record<string, unknown> = {}) {
    if (!doc) return;
    const def = definition(type);
    if (!def) return;
    const id = nextId(type, doc);
    const split = insertAt ? doc.edges.find((e) => edgeId(e) === insertAt) : undefined;
    if (!at && !addAt && !split && def.inputs.length) appendFrom ??= openEnd(doc, definition, selected);
    const source = appendFrom && doc.nodes.find((n) => n.id === appendFrom!.node);
    const from = split && doc.nodes.find((n) => n.id === split.from);
    const to = split && doc.nodes.find((n) => n.id === split.to);
    const right = doc.nodes.reduce((max, n) => Math.max(max, n.x), -CARD_WIDTH);
    let position =
      at ??
      addAt ??
      (source
        ? { x: source.x + CARD_WIDTH + GAP, y: source.y + (source.type === 'agent' && appendFrom?.port === 'tools' ? 160 : 0) }
        : { x: right + CARD_WIDTH + GAP, y: 160 });
    if (from && to) {
      position = { x: from.x + CARD_WIDTH + GAP, y: to.y };
      const room = position.x + CARD_WIDTH + GAP - to.x;
      if (room > 0) doc.nodes.filter((n) => n.x >= to.x).forEach((n) => (n.x += room));
    }
    if (source && !at && !addAt)
      while (doc.nodes.some((n) => Math.abs(n.x - position.x) < CARD_WIDTH && Math.abs(n.y - position.y) < 120)) position.y += 160;
    doc.nodes.push({
      id,
      type,
      x: position.x,
      y: position.y,
      config: { ...selectSecret(def.fields, defaultsFor(def.fields), options), ...config },
    });
    if (split) {
      doc.edges = doc.edges.filter((e) => e !== split);
      if (def.inputs.length) doc.edges.push({ from: split.from, fromPort: split.fromPort, to: id, toPort: def.inputs[0] });
      if (def.outputs.length) doc.edges.push({ from: id, fromPort: def.outputs[0], to: split.to, toPort: split.toPort });
    }
    if (source && appendFrom && def.inputs.length)
      doc.edges.push({ from: source.id, fromPort: appendFrom.port, to: id, toPort: def.inputs[0] });
    insertAt = null;
    appendFrom = null;
    addAt = null;
    changed();
    select(id);
  }

  // One next step gets the new rows, several next steps stay as they are
  function splitRows(node: string, column: string, port: string) {
    const next = doc?.edges.filter((e) => e.from === node && e.fromPort === port) ?? [];
    insertAt = next.length === 1 ? edgeId(next[0]) : null;
    appendFrom = insertAt ? null : { node, port };
    addAt = null;
    addNode('splitout', undefined, { Field: column });
  }

  function openAppend(node: string, port: string) {
    appendFrom = { node, port };
    insertAt = null;
    document.getElementById(PALETTE_ID)?.showPopover();
  }

  const linkTo = (target: string, from: { node: string; port: string }) =>
    connect({
      source: from.node,
      sourceHandle: from.port,
      target,
      targetHandle: definition(doc?.nodes.find((n) => n.id === target)?.type ?? '')?.inputs[0] ?? 'main',
    });

  function toggleLink(target: string) {
    const from = appendFrom;
    if (!doc || !from) return;
    const kept = doc.edges.filter((e) => !(e.from === from.node && e.fromPort === from.port && e.to === target));
    if (kept.length === doc.edges.length) return linkTo(target, from);
    doc.edges = kept;
    changed();
  }

  // A line dropped on a step connects to it, one dropped on the canvas opens the step list
  const dropLine: OnConnectEnd = (event, line) => {
    const handle = line.fromHandle;
    if (!doc || !toFlow || line.toHandle || handle?.type !== 'source') return;
    const { clientX: x, clientY: y } = 'changedTouches' in event ? event.changedTouches[0] : event;
    const under = document.elementFromPoint(x, y);
    if (!under?.closest('.canvas')) return;
    const from = { node: handle.nodeId, port: handle.id ?? 'main' };
    const hit = doc.nodes.find((n) => n.id === under.closest<HTMLElement>('.svelte-flow__node')?.dataset.id);
    if (hit) {
      if (definition(hit.type)?.inputs.length) linkTo(hit.id, from);
      return;
    }
    const spot = toFlow({ x, y });
    // The click that ends the drag would close the list again
    setTimeout(() => {
      openAppend(from.node, from.port);
      addAt = { x: Math.round(spot.x / 8) * 8, y: Math.round((spot.y - 56) / 8) * 8 };
    });
  };

  function runStep(id: string) {
    select(id);
    testRequest = { id, n: (testRequest?.n ?? 0) + 1 };
  }

  const nodesFor = (ids: string[]) => doc?.nodes.filter((node) => ids.includes(node.id)) ?? [];

  function toggleNodes(ids: string[]) {
    const nodes = nodesFor(ids);
    if (!nodes.length) return;
    const disabled = !nodes.every((node) => node.disabled);
    for (const node of nodes) node.disabled = disabled;
    changed();
  }

  function duplicate(id: string) {
    const node = doc?.nodes.find((n) => n.id === id);
    if (!doc || !node) return;
    const copy: WorkflowNode = { ...$state.snapshot(node), id: nextId(node.type, doc), x: node.x + 40, y: node.y + 40 };
    if (copy.name) copy.name = `${copy.name} copy`;
    doc.nodes.push(copy);
    changed();
    select(copy.id);
  }

  function addNote(at?: XYPosition) {
    if (!doc) return;
    const pane = document.querySelector('.canvas')?.getBoundingClientRect();
    const center = at
      ? { x: at.x + 120, y: at.y + 80 }
      : toFlow && pane
        ? toFlow({ x: pane.left + pane.width / 2, y: pane.top + pane.height / 3 })
        : { x: 0, y: 0 };
    doc.notes ??= [];
    const notes = doc.notes;
    let n = notes.length + 1;
    while (notes.some((x) => x.id === `note${n}`)) n++;
    notes.push({
      id: `note${n}`,
      x: Math.round((center.x - 120) / 8) * 8,
      y: Math.round((center.y - 80) / 8) * 8,
      width: 240,
      height: 160,
      text: '',
    });
    changed();
    select(null);
    selectedNote = `note${n}`;
  }

  function removeNote(id: string) {
    if (!doc?.notes) return;
    doc.notes = doc.notes.filter((n) => n.id !== id);
    selectedNote = null;
    notify.info('Note deleted', { key: 'note-delete', action: { label: 'Undo', onClick: undo } });
    changed();
  }

  function openInsert(id: string) {
    insertAt = id;
    document.getElementById(PALETTE_ID)?.showPopover();
  }

  function removeNode(...ids: string[]) {
    if (!doc || !ids.length) return;
    const first = doc.nodes.find((n) => n.id === ids[0]);
    notify.info(ids.length > 1 ? `${ids.length} steps deleted` : `${first ? titleOf(first) : 'Step'} deleted`, {
      key: 'step-delete',
      action: { label: 'Undo', onClick: undo },
    });
    doc.nodes = doc.nodes.filter((n) => !ids.includes(n.id));
    doc.edges = doc.edges.filter((e) => !ids.includes(e.from) && !ids.includes(e.to));
    errors = errors.filter((e) => !e.nodeId || !ids.includes(e.nodeId));
    changed();
    close();
  }

  function removeEdge(id: string) {
    if (!doc) return;
    doc.edges = doc.edges.filter((e) => edgeId(e) !== id);
    selectedEdge = null;
    changed();
  }

  function connect(c: Connection) {
    if (!doc || !c.source || !c.target || c.source === c.target) return;
    const edge = { from: c.source, fromPort: c.sourceHandle ?? 'main', to: c.target, toPort: c.targetHandle ?? 'main' };
    if (doc.edges.some((e) => edgeId(e) === edgeId(edge))) return;
    doc.edges.push(edge);
    changed();
    pulse(edge.to, edge.toPort);
  }

  function pulse(node: string, port: string) {
    if (matchMedia('(prefers-reduced-motion: reduce)').matches) return;
    document
      .querySelector(`.svelte-flow__handle.target[data-nodeid="${CSS.escape(node)}"][data-handleid="${CSS.escape(port)}"]`)
      ?.animate([{ boxShadow: '0 0 0 3px var(--accent)' }, { boxShadow: '0 0 0 14px transparent' }], { duration: 360, easing: 'ease-out' });
  }

  function onfieldchange(nodeId: string, key: string) {
    errors = errors.filter((e) => !(e.nodeId === nodeId && e.field === key));
    const node = doc?.nodes.find((n) => n.id === nodeId);
    if (doc && key === 'OnError' && node?.config.OnError !== 'ErrorOutput')
      doc.edges = doc.edges.filter((e) => !(e.from === nodeId && e.fromPort === 'error'));
    changed(`${nodeId}:${key}`);
  }

  function recordRevision(version: number, active?: boolean, webhookId?: string) {
    if (!doc) return;
    doc.version = version;
    const saved = JSON.parse(savedJson) as Workflow;
    saved.version = version;
    if (active !== undefined) saved.active = active;
    // the server keeps the real hash, this only marks the url as set
    for (const node of [...doc.nodes, ...saved.nodes]) if (node.id === webhookId) node.config.TokenHash = true;
    savedJson = JSON.stringify(saved);
    baseline = JSON.stringify(doc);
  }

  async function save(): Promise<boolean> {
    if (!doc || saving || switching) return false;
    saving = true;
    try {
      const saved = doc.id ? await api.put<Workflow>(`/api/workflows/${doc.id}`, doc) : await api.post<Workflow>('/api/workflows', doc);
      errors = [];
      dirty = false;
      setLeaveGuard(null);
      notify.success(`${saved.name} saved`, { key: 'workflow-save' });
      remember({ id: saved.id!, name: saved.name });
      if (!doc.id) {
        navigate(`/workflows/${saved.id}`, true);
        return true;
      }
      saved.nodes.forEach((n) => (n.config ??= {}));
      doc = saved;
      baseline = JSON.stringify(doc);
      savedJson = baseline;
      revision++;
      recheck();
      return true;
    } catch (e) {
      errors = e instanceof ApiError ? e.errors : [];
      revision++;
      if (e instanceof ApiError && e.status === 0)
        notify.error('Not saved. Keep this tab open and save again when Reef is back.', { key: 'workflow-save' });
      else notify.fail(e, 'workflow-save');
      const first = errors.find((x) => x.nodeId);
      if (first?.nodeId) select(first.nodeId);
      else if (errors.some((x) => x.field === 'MaxPasses')) settings?.showPopover();
      return false;
    } finally {
      saving = false;
    }
  }

  async function removeWorkflow() {
    if (!doc?.id) return;
    const { id, name } = doc;
    settings?.hidePopover();
    const ok = await confirm({
      title: `Delete ${name}?`,
      message: 'The workflow, its run history and its Smart Sync state are deleted.',
      confirm: 'Delete workflow',
      danger: true,
    });
    if (!ok) return;
    try {
      await api.del(`/api/workflows/${id}`);
      forget(id!);
      dirty = false;
      setLeaveGuard(null);
      notify.success(`${name} deleted`, { key: 'workflow-delete' });
      navigate('/workflows');
    } catch (e) {
      notify.fail(e, 'workflow-delete');
    }
  }

  async function runNow(trigger?: string) {
    if (readonly || live || running || saving) return;
    if ((dirty || !doc?.id) && !(await save())) return;
    if (!doc?.id) return;
    running = true;
    tests = {};
    try {
      const started = await runWorkflow(doc, trigger);
      if (!started) return;
      const ended = await api.get<WorkflowExecution>(`/api/workflow-executions/${started.id}`);
      show(ended);
      setQuery('run', null);
      remember({
        id: doc.id,
        name,
        status: ended.status === 'Failed' ? 'err' : ended.status === 'Waiting' || ended.errorMessage ? 'warn' : 'ok',
      });
      const failed = ended.nodes.find((n) => n.status === 'Failed');
      if (failed) select(failed.nodeId);
      revision++;
    } catch (e) {
      notify.fail(e, `run-${doc.id}`);
    } finally {
      running = false;
    }
  }

  function editingText() {
    const active = document.activeElement as HTMLElement | null;
    return active?.isContentEditable || active?.matches('textarea, select, input:not([type="checkbox"], [type="radio"], [type="button"])');
  }

  function onkeydown(e: KeyboardEvent) {
    if (e.defaultPrevented || e.isComposing || !doc || document.querySelector('dialog[open]')) return;
    const active = document.activeElement as HTMLElement | null;
    const mod = e.ctrlKey || e.metaKey;
    const key = e.key.toLowerCase();
    if (mod && key === 's') {
      e.preventDefault();
      if (!readonly) save();
      return;
    }
    if (editingText()) return;
    if (mod && !e.altKey && !e.shiftKey && key === 'a') {
      e.preventDefault();
      window.getSelection()?.removeAllRanges();
      selectAll();
      return;
    }
    if (e.key === 'Escape') {
      clearSelection();
      return;
    }
    if (!mod && !e.shiftKey && !e.altKey && key === 'l') {
      logsOpen = !logsOpen;
      return;
    }
    if (readonly) {
      if (mod && !e.altKey && ['d', 'z', 'y'].includes(key)) e.preventDefault();
      return;
    }
    if (e.key === 'Enter' && active?.classList.contains('svelte-flow__node') && active.dataset.id) {
      e.preventDefault();
      select(active.dataset.id);
      return;
    }
    if (e.key === '/') {
      e.preventDefault();
      document.getElementById(PALETTE_ID)?.showPopover();
      return;
    }
    if (e.shiftKey && !mod && e.key.toLowerCase() === 's') {
      e.preventDefault();
      addNote();
      return;
    }
    if (!mod && !e.shiftKey && e.key.toLowerCase() === 'd' && picked().cards.length) {
      toggleNodes(picked().cards);
      return;
    }
    if (mod && e.key.toLowerCase() === 'd') {
      e.preventDefault();
      const { cards, notes } = picked();
      duplicatePicked(cards, notes);
      return;
    }
    if (e.shiftKey && e.altKey && !mod && e.code === 'KeyT') {
      e.preventDefault();
      tidyUp();
      return;
    }
    if (e.key === 'F2' && picked().cards.length === 1) {
      e.preventDefault();
      renameStep(picked().cards[0]);
      return;
    }
    if (mod && e.key.toLowerCase() === 'z') {
      e.preventDefault();
      if (e.shiftKey) redo();
      else undo();
    } else if (mod && e.key.toLowerCase() === 'y') {
      e.preventDefault();
      redo();
    } else if (e.key === 'Delete' || e.key === 'Backspace') {
      const { cards, notes } = picked();
      if (cards.length || notes.length) {
        e.preventDefault();
        if (cards.length) removeNode(...cards);
        for (const id of notes) removeNote(id);
      } else if (selectedEdge) {
        e.preventDefault();
        removeEdge(selectedEdge);
      }
    }
  }

  function blocked() {
    return !doc || editingText() || !!document.querySelector('dialog[open]') || !!window.getSelection()?.toString();
  }

  function resultJson() {
    return executionReport(
      doc!,
      run!,
      dirty,
      catalog.map((def) => def.type),
    );
  }

  function picked() {
    const chosen = nodes.filter((n) => n.selected);
    const cards = chosen.filter((n) => n.type === 'card').map((n) => n.id);
    const notes = chosen.filter((n) => n.type === 'note').map((n) => n.id);
    if (!cards.length && selected) cards.push(selected);
    if (!notes.length && selectedNote) notes.push(selectedNote);
    return { cards, notes };
  }

  function oncopy(e: ClipboardEvent) {
    if (e.defaultPrevented || blocked()) return;
    if (readonly) {
      if (run && e.type === 'copy' && nodes.some((n) => n.selected)) {
        e.preventDefault();
        e.clipboardData?.setData('text/plain', resultJson());
        notify.success('Copied', { key: 'canvas-copy' });
      }
      return;
    }
    const { cards, notes } = picked();
    if (!cards.length && !notes.length) return;
    e.preventDefault();
    e.clipboardData?.setData('text/plain', JSON.stringify(clipOf(doc!, cards, notes), null, 2));
    if (e.type === 'cut') {
      if (cards.length) removeNode(...cards);
      for (const id of notes) removeNote(id);
    } else notify.success(cards.length + notes.length === 1 ? 'Copied' : `Copied ${cards.length + notes.length}`, { key: 'canvas-copy' });
  }

  function onpaste(e: ClipboardEvent) {
    const field = document.activeElement;
    const oneLine = field instanceof HTMLInputElement && field.type === 'text' && !field.closest('.inspector');
    if (!oneLine && blocked()) return;
    const clip = readClip(e.clipboardData?.getData('text/plain') ?? '');
    if (!clip || !doc || view !== 'editor') return;
    e.preventDefault();
    if (oneLine) field.blur();
    const pane = document.querySelector('.canvas')?.getBoundingClientRect();
    const at = toFlow && pane ? toFlow(pointer ?? { x: pane.left + pane.width / 3, y: pane.top + pane.height / 3 }) : { x: 0, y: 0 };
    insertClip(clip, at);
  }

  async function pasteAt(at: XYPosition) {
    const text = await navigator.clipboard.readText().catch(() => null);
    if (text === null) {
      notify.info('The browser blocked the clipboard. Press Ctrl V to paste.', { key: 'canvas-paste' });
      return;
    }
    const clip = readClip(text);
    if (clip) insertClip(clip, at);
    else notify.info('Nothing to paste. Copy steps first.', { key: 'canvas-paste' });
  }

  function insertClip(clip: WorkflowClip, at: XYPosition) {
    if (!doc) return;
    if (!doc.name && clip.name) doc.name = clip.name;
    const untouched = !doc.id && !doc.edges.length && doc.nodes.length === 1 && definition(doc.nodes[0].type)?.group === 'Triggers';
    if (untouched && clip.nodes.some((n) => definition(n.type)?.group === 'Triggers')) doc.nodes = [];
    const pasted = pasteClip(doc!, clip, at, (type) => !!definition(type));
    if (pasted.skipped)
      notify.warning(`${pasted.skipped} unknown ${pasted.skipped === 1 ? 'step was' : 'steps were'} left out`, { key: 'canvas-paste' });
    if (!pasted.nodes.length && !pasted.notes.length) return;
    selected = null;
    selectedNote = null;
    const cramped = pasted.nodes.some((a, i) =>
      pasted.nodes.some((b, j) => i < j && Math.abs(a.x - b.x) < CARD_WIDTH + 24 && Math.abs(a.y - b.y) < 80),
    );
    if (cramped) {
      tidy(doc!, cardHeight);
      notify.info('Steps rearranged', { key: 'canvas-paste', action: { label: 'Undo', onClick: undo } });
    }
    nodes = nodes.map((n) => (n.selected ? { ...n, selected: false } : n));
    pickNext = [...pasted.nodes, ...pasted.notes].map((n) => n.id);
    changed();
    if (pasted.nodes.length) check();
  }

  function cardHeight(node: WorkflowNode) {
    const def = definition(node.type);
    return def ? portsHeight(outputsOf(def, node.config).length) : 0;
  }

  function tidyUp() {
    if (!doc) return;
    tidy(doc, cardHeight);
    changed();
    setTimeout(() => fit?.(), 50);
  }

  function selectAll() {
    nodes = nodes.map((n) => (n.selected ? n : { ...n, selected: true }));
  }

  function clearSelection() {
    if (panel !== 'closed') close();
    selected = null;
    selectedNote = null;
    selectedEdge = null;
    nodes = nodes.map((n) => (n.selected ? { ...n, selected: false } : n));
    edges = edges.map((e) => (e.selected ? { ...e, selected: false } : e));
  }

  function renameStep(id: string) {
    select(id);
    renameRequest = { id };
  }

  function duplicatePicked(cards: string[], notes: string[]) {
    if (!doc || !(cards.length || notes.length)) return;
    if (cards.length === 1 && !notes.length) {
      duplicate(cards[0]);
      return;
    }
    const clip = $state.snapshot(clipOf(doc, cards, notes)) as WorkflowClip;
    const boxes = [...clip.nodes, ...clip.notes];
    insertClip(clip, { x: Math.min(...boxes.map((b) => b.x)) + 40, y: Math.min(...boxes.map((b) => b.y)) + 40 });
  }

  function openMenu(at: XYPosition, target: Element): boolean {
    if (!doc || readonly || !toFlow) return false;
    const spot = toFlow(at);
    const snapped = { x: Math.round(spot.x / 8) * 8, y: Math.round(spot.y / 8) * 8 };
    const id = target.closest<HTMLElement>('.svelte-flow__node')?.dataset.id;
    if (id && !nodes.find((n) => n.id === id)?.selected) {
      clearSelection();
      nodes = nodes.map((n) => (n.id === id ? { ...n, selected: true } : n));
    }
    const { cards, notes } = picked();
    const whole: MenuItem[][] = [
      [{ label: 'Tidy up', keys: 'Shift Alt T', run: tidyUp }],
      [
        { label: 'Select all', keys: 'Ctrl A', run: selectAll },
        { label: 'Clear selection', keys: 'Esc', disabled: !cards.length && !notes.length && !selectedEdge, run: clearSelection },
      ],
    ];
    if (!id) {
      menu?.show(at, [
        [
          {
            label: 'Add step',
            keys: '/',
            run: () => {
              addAt = snapped;
              document.getElementById(PALETTE_ID)?.showPopover();
            },
          },
          { label: 'Add note', keys: 'Shift S', run: () => addNote(snapped) },
          { label: 'Paste', keys: 'Ctrl V', disabled: !navigator.clipboard?.readText, run: () => pasteAt(snapped) },
        ],
        ...whole,
      ]);
      return true;
    }
    const step = cards.length === 1 && !notes.length ? doc.nodes.find((n) => n.id === cards[0]) : undefined;
    const single: MenuItem[] = step
      ? [
          { label: 'Open', keys: 'Enter', run: () => select(step.id) },
          ...(definition(step.type)?.inputs.length ? [{ label: 'Run step', run: () => runStep(step.id) }] : []),
          { label: 'Rename', keys: 'F2', run: () => renameStep(step.id) },
        ]
      : [];
    menu?.show(at, [
      single,
      [
        ...(cards.length
          ? [{ label: nodesFor(cards).every((node) => node.disabled) ? 'Enable' : 'Disable', keys: 'D', run: () => toggleNodes(cards) }]
          : []),
        { label: 'Copy', keys: 'Ctrl C', run: () => copyText(JSON.stringify(clipOf(doc!, cards, notes), null, 2)) },
        { label: 'Duplicate', keys: 'Ctrl D', run: () => duplicatePicked(cards, notes) },
      ],
      ...whole,
      [
        {
          label: 'Delete',
          keys: 'Del',
          danger: true,
          run: () => {
            if (cards.length) removeNode(...cards);
            for (const note of notes) removeNote(note);
          },
        },
      ],
    ]);
    return true;
  }

  function ondrop(e: DragEvent) {
    const type = e.dataTransfer?.getData('application/x-reef-node');
    if (!type || !toFlow) return;
    e.preventDefault();
    const p = toFlow({ x: e.clientX, y: e.clientY });
    addNode(type, { x: Math.round((p.x - CARD_WIDTH / 2) / 8) * 8, y: Math.round((p.y - 40) / 8) * 8 });
  }
</script>

<svelte:window {onkeydown} {oncopy} oncut={oncopy} {onpaste} />

<Page
  bar
  crumbs={[
    { label: 'Workflows', href: '/workflows' },
    {
      label: name,
      value: doc?.name ?? '',
      renaming: isNew,
      running: live,
      onrename: doc
        ? (value) => {
            doc!.name = value;
            changed('name');
          }
        : undefined,
    },
  ]}
>
  {#snippet status()}
    {#if saving || dirty}<span>{saving ? 'Saving' : 'Unsaved'}</span>{/if}
  {/snippet}
  {#snippet actions()}
    {#if doc}
      <ActiveSwitch
        workflow={doc}
        disabled={saving}
        bind:busy={switching}
        onchange={(active) => (doc!.active = active)}
        onsaved={(active, version) => recordRevision(version, active)}
      />
      <button
        type="button"
        class="btn icon"
        popovertarget="wf-settings"
        aria-label="Workflow settings"
        {@attach tooltip(() => 'Workflow settings')}
      >
        <Settings2 size={15} />
      </button>
      <div id="wf-settings" popover bind:this={settings} class="popover">
        {#if doc.id && isAdmin()}<McpSwitch workflowId={doc.id} />{/if}
        <label for="wf-passes" {@attach tooltip(() => 'Stops a run when one step runs more often than this, to end loops without an exit')}>
          Pass limit per step
        </label>
        <input
          id="wf-passes"
          type="number"
          class="num"
          value={doc.maxPasses}
          aria-invalid={errors.some((e) => e.field === 'MaxPasses') ? 'true' : undefined}
          oninput={(e) => {
            doc!.maxPasses = Number(e.currentTarget.value);
            changed('passes');
          }}
        />
        {#if doc.id}<button type="button" class="btn danger" onclick={removeWorkflow}>Delete workflow</button>{/if}
      </div>
    {/if}
    <button
      type="button"
      class="btn primary"
      aria-busy={saving}
      disabled={!dirty || saving}
      {@attach tooltip(() =>
        connection.state === 'offline' ? 'Reef is offline. Keep this tab open and save again when it is back.' : 'Ctrl S',
      )}
      onclick={save}
    >
      Save
    </button>
  {/snippet}

  <div
    class="editor"
    bind:clientWidth={editorWidth}
    style:--logs={logsOpen ? `${logsHeight}px` : '37px'}
    style:--runs={view === 'executions' ? '280px' : '0px'}
    style:--inspector={inspectorWidth === null ? null : `${inspectorWidth}px`}
  >
    {#if doc && catalog.length}
      {#if view === 'executions' && doc.id}
        <div class="runlist">
          <RunList workflowId={doc.id} current={run?.id ?? null} reload={runsReload} onpick={(id) => setQuery('run', id)} />
        </div>
      {/if}
      <div
        class={['canvas', { inset: panel !== 'closed', far: zoom < 0.55 }]}
        {@attach fromAction(rightClick, () => openMenu)}
        onpointermove={(e) => (pointer = { x: e.clientX, y: e.clientY })}
        onpointerleave={() => (pointer = null)}
        role="application"
        aria-label="Workflow canvas"
        ondragover={(e) => {
          if (e.dataTransfer?.types.includes('application/x-reef-node')) {
            e.preventDefault();
            e.dataTransfer.dropEffect = 'copy';
          }
        }}
        {ondrop}
      >
        <SvelteFlow
          bind:nodes
          bind:edges
          {nodeTypes}
          {edgeTypes}
          deleteKey={[]}
          nodesDraggable={!readonly}
          nodesConnectable={!readonly}
          selectionOnDrag={!readonly}
          panOnDrag={[1, 2]}
          panOnScroll
          zoomActivationKey="Control"
          selectionMode={SelectionMode.Partial}
          edgesFocusable={false}
          minZoom={0.1}
          maxZoom={1.6}
          snapGrid={[8, 8]}
          proOptions={{ hideAttribution: true }}
          onconnect={connect}
          onconnectend={dropLine}
          onnodeclick={({ node, event }) => {
            if (readonly) {
              if (node.type === 'card') {
                selected = node.id;
                logsOpen = true;
                revision++;
              }
            } else if (node.type === 'note') {
              select(null);
              selectedNote = node.id;
              revision++;
            } else if (!(event.shiftKey || event.ctrlKey || event.metaKey)) select(node.id);
          }}
          onnodepointerenter={({ node }) => (trace.node = node.id)}
          onnodepointerleave={() => (trace.node = null)}
          onedgeclick={({ edge }) => {
            selectedEdge = edge.id;
            selected = null;
            if (panel === 'node') panel = 'closed';
            revision++;
          }}
          onpaneclick={() => {
            selectedEdge = null;
            selectedNote = null;
            if (panel === 'node') close();
            revision++;
          }}
          onnodedragstop={({ nodes: moved }) => {
            let moves = false;
            for (const m of moved) {
              const target = doc!.nodes.find((n) => n.id === m.id) ?? doc!.notes?.find((n) => n.id === m.id);
              // Snapping alone is no move
              if (target && (Math.abs(target.x - m.position.x) >= 8 || Math.abs(target.y - m.position.y) >= 8)) {
                target.x = m.position.x;
                target.y = m.position.y;
                moves = true;
              }
            }
            if (moves) changed();
          }}
          onmove={(_, viewport) => (zoom = viewport.zoom)}
        >
          {#if readonly && run}
            <Panel position="top-left">
              <div class="runhead">
                <div>
                  <strong>{formatMoment(run.startedAt)}</strong>
                  <p class="muted">
                    <span class={{ err: run.status === 'Failed' }}>{runOutcome(run)}</span> · Version
                    <span class="num">{run.workflowVersion}</span>
                    · {titleOf(
                      doc.nodes.find((n) => n.id === run!.triggerNodeId) ?? { id: run.triggerNodeId, type: '', x: 0, y: 0, config: {} },
                    )}
                  </p>
                </div>
                <button
                  type="button"
                  class="btn icon"
                  aria-label="Copy result"
                  {@attach tooltip(() => 'Copy result')}
                  onclick={() => copyText(resultJson())}
                >
                  <Copy size={15} />
                </button>
                <button type="button" class="btn icon" aria-label="Retry" {@attach tooltip(() => 'Run again')} onclick={retryRun}>
                  <RotateCcw size={15} />
                </button>
                <button type="button" class="btn icon" aria-label="Delete run" {@attach tooltip(() => 'Delete run')} onclick={deleteRun}>
                  <Trash2 size={15} />
                </button>
              </div>
            </Panel>
          {/if}
          {#if doc.id}
            <Panel position="top-center">
              <div class="views" role="tablist" aria-label="Workflow views">
                <button type="button" role="tab" aria-selected={view === 'editor'} onclick={() => setQuery('view', null)}>Editor</button>
                <button type="button" role="tab" aria-selected={view === 'executions'} onclick={() => setQuery('view', 'executions')}>
                  Executions
                </button>
              </div>
            </Panel>
          {/if}
          <Background variant={BackgroundVariant.Dots} gap={20} size={1.2} patternColor="var(--dot)" bgColor="var(--bg)" />
          <WorkflowToolbar
            {catalog}
            {zoom}
            {running}
            {live}
            {readonly}
            runHint={dirty ? 'Save and run from the manual trigger' : 'Run from the manual trigger'}
            onnote={() => addNote()}
            onrun={() => runNow()}
            onstop={runs.latest[doc.id ?? '']?.status === 'Running' ? stopLatest : undefined}
            canUndo={revision >= 0 && history.canUndo}
            canRedo={revision >= 0 && history.canRedo}
            {links}
            setupOpen={panel === 'setup'}
            issueCount={issues?.length ?? 0}
            onsetup={toggleSetup}
            onlink={toggleLink}
            onadd={addNode}
            onundo={undo}
            onredo={redo}
            ontidy={tidyUp}
            onclose={() =>
              setTimeout(() => {
                insertAt = null;
                appendFrom = null;
                addAt = null;
              })}
            register={(t, r, f) => {
              fit = f;
              toFlow = t;
              reveal = r;
            }}
          />
        </SvelteFlow>
      </div>

      <ContextMenu bind:this={menu} label="Canvas" />
      <div class={['logbar', { inset: panel !== 'closed' }]}>
        <RunLogs
          {run}
          {live}
          {arrived}
          pinned={!!run && pinnedRun === run.id}
          bind:open={logsOpen}
          bind:height={logsHeight}
          focus={selected}
          typeOf={(id) => doc!.nodes.find((x) => x.id === id)?.type ?? ''}
          iconOf={(id) => definition(doc!.nodes.find((x) => x.id === id)?.type ?? '')?.icon ?? ''}
          titleOf={(id) => {
            const n = doc!.nodes.find((x) => x.id === id);
            return n ? titleOf(n) : id;
          }}
          onselect={(id) => {
            if (!doc!.nodes.some((n) => n.id === id)) return;
            if (readonly) {
              selected = id;
              revision++;
            } else select(id);
          }}
          onlatest={showLatest}
        />
      </div>
      {#if panel === 'node' && selectedNode && selectedDef}
        <NodeInspector
          workflow={doc}
          node={selectedNode}
          def={selectedDef}
          {options}
          {errors}
          {run}
          {tests}
          {dirty}
          {testRequest}
          {renameRequest}
          ran={ranSteps?.id === run?.id ? ranSteps?.prints : null}
          ontest={(prints, results) => (tests = withTest(tests, prints, results))}
          onsplit={isTool(doc, selectedNode.id) ? undefined : (column, port) => splitRows(selectedNode!.id, column, port)}
          onchange={(key) => onfieldchange(selectedNode!.id, key)}
          onversion={(version, webhookId) => {
            recordRevision(version, undefined, webhookId);
            recheck();
            revision++;
          }}
          onrename={(value) => {
            selectedNode!.name = value || null;
            changed(`${selectedNode!.id}:name`);
          }}
          onremove={() => removeNode(selectedNode!.id)}
          onclose={close}
          onresize={resizePanel}
          labelOf={(id) => {
            const n = doc!.nodes.find((x) => x.id === id);
            return n ? titleOf(n) : id;
          }}
          onnote={(patch) => {
            Object.assign(selectedNode!, patch);
            changed(`${selectedNode!.id}:note`);
          }}
        />
      {:else if panel === 'setup'}
        <SetupPanel
          steps={setupSteps}
          general={generalIssues}
          checked={issues !== null}
          onopen={openIssue}
          onclose={close}
          onresize={resizePanel}
        />
      {/if}
    {:else if failed}
      <div class="failed"><RetryLoad what="workflow" onretry={load} /></div>
    {/if}
  </div>
</Page>

<style>
  .editor {
    position: relative;
    flex: 1;
    min-height: 0;
  }
  .failed {
    padding: 48px 16px;
  }
  .canvas {
    container: canvas / inline-size;
    position: absolute;
    inset: 0 0 var(--logs) var(--runs);
  }
  .canvas.inset,
  .logbar.inset {
    right: var(--inspector);
  }
  .runlist {
    position: absolute;
    inset: 0 auto var(--logs) 0;
    display: flex;
  }
  .logbar {
    position: absolute;
    inset: auto 0 0 0;
    height: var(--logs);
    display: flex;
    flex-direction: column;
  }
  .logbar > :global(*) {
    flex: 1;
  }
  .runhead {
    margin-top: 48px;
    display: flex;
    align-items: center;
    gap: 8px;
    padding: 8px 10px 8px 14px;
    background: var(--surface);
    border: 1px solid var(--line-strong);
    border-radius: var(--radius);
    box-shadow: 0 2px 8px var(--shadow);
    font-size: 13px;
  }
  .runhead > div {
    margin-right: 8px;
  }
  .runhead p {
    margin: 2px 0 0;
  }
  .runhead .err {
    color: var(--err);
  }
  .views {
    display: flex;
    gap: 2px;
    padding: 3px;
    background: var(--surface);
    border: 1px solid var(--line-strong);
    border-radius: var(--radius);
    box-shadow: 0 2px 8px var(--shadow);
  }
  .views button {
    padding: 5px 12px;
    border: 0;
    border-radius: var(--radius);
    background: none;
    color: var(--soft);
    font: inherit;
    font-size: 13px;
    cursor: pointer;
  }
  .views button[aria-selected='true'] {
    background: var(--hover);
    color: var(--ink);
    font-weight: 500;
  }
  .popover:popover-open {
    display: grid;
  }
  .popover {
    position: fixed;
    inset: 52px 16px auto auto;
    margin: 0;
    width: 220px;
    gap: 6px;
    padding: 12px;
    border: 1px solid var(--line-strong);
    border-radius: var(--radius);
    background: var(--surface);
    color: var(--ink);
    box-shadow: 0 8px 24px var(--shadow);
  }
  .canvas :global(.svelte-flow) {
    --xy-edge-stroke: var(--edge);
    --xy-edge-stroke-width: 1.5;
    --xy-connectionline-stroke: var(--accent);
    --xy-minimap-background-color: var(--surface);
    --xy-minimap-mask-background-color: var(--shadow);
    --xy-minimap-node-background-color: var(--line-strong);
    background: var(--bg);
  }
  .canvas.far :global(.card:not(.failed, .warned) .foot),
  .canvas.far :global(.card:is(.named, .trigger) .body),
  .canvas.far :global(.card:not(.named, .trigger):has(.body) .head) {
    display: none;
  }
  .canvas.far :global(.card .title),
  .canvas.far :global(.card .body) {
    font-size: 24px;
    font-weight: 600;
    color: var(--ink);
  }
  @media (prefers-reduced-motion: reduce) {
    .canvas :global(.svelte-flow__edge.animated path) {
      animation: none;
    }
  }
  .canvas :global(.svelte-flow__node.selected .card),
  .canvas :global(.svelte-flow__node:focus-visible) {
    outline: none;
  }
  .canvas :global(.svelte-flow__node:focus-visible .card) {
    outline: 2px solid var(--accent);
    outline-offset: 2px;
  }
</style>
