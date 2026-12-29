<script lang="ts">
  import RetryLoad from '../components/RetryLoad.svelte';
  import { isAdmin } from '../lib/session.svelte';
  import { peek } from '../lib/responseCache';
  import { overviewTabs } from '../lib/nav';
  import { Pencil, Play, RefreshCw, Square } from '@lucide/svelte';
  import StrokeBackground from '../components/StrokeBackground.svelte';
  import Page from '../components/Page.svelte';
  import Pager from '../components/Pager.svelte';
  import Sheet from '../components/Sheet.svelte';
  import SortButton from '../components/SortButton.svelte';
  import { sorting } from '../lib/sorting.svelte';
  import StatusMark from '../components/StatusMark.svelte';
  import { api } from '../lib/api';
  import { formatDateTime, formatDuration, formatRelative } from '../lib/format';
  import { notify } from '../lib/notify';
  import { urlPaging } from '../lib/paging.svelte';
  import { queryString } from '../lib/query';
  import { match, navigate, route, setQuery } from '../lib/router.svelte';
  import { shownStatus } from '../lib/runOutcome';
  import { statusKind, statusLabel } from '../lib/status';
  import { tooltip } from '../lib/tooltip';
  import { stopRun } from '../lib/runs.svelte';
  import { listWorkflows, runWorkflow } from '../lib/workflows';
  import type { PagedResult } from '../models/PagedResult';
  import type { Workflow } from '../models/Workflow';
  import { stepTitle } from '../workflow/graph';
  import RequestView from '../workflow/RequestView.svelte';
  import type { WorkflowCatalog } from '../models/WorkflowCatalog';
  import type { WorkflowExecution } from '../models/WorkflowExecution';

  const paging = urlPaging(25);
  const sort = sorting('executions');
  const detailId = $derived(match('/executions/:id', route.path)?.id ?? null);
  const workflowFilter = $derived(route.query.get('workflow') ?? '');
  const statusFilter = $derived(route.query.get('status') ?? '');
  const search = $derived(route.query.get('search') ?? '');
  const hours = $derived(route.query.get('hours') ?? '');

  const runsUrl = () =>
    `/api/workflow-executions?${queryString({ page: paging.page, pageSize: paging.size, workflowId: workflowFilter, status: statusFilter, search, hours, ...sort.query })}`;
  const seed = peek<PagedResult<WorkflowExecution>>(runsUrl());

  let workflows = $state<Workflow[]>(peek('/api/workflows') ?? []);
  let labels = $state<Record<string, string>>({});
  let runs = $state<WorkflowExecution[]>(seed?.data ?? []);
  let total = $state(seed?.totalCount ?? 0);
  let pages = $state(Math.max(1, seed?.totalPages ?? 1));
  let loaded = $state(seed !== undefined);
  let failed = $state(false);
  let detail = $state<WorkflowExecution | null>(null);
  let detailFailed = $state(false);
  let rerunning = $state(false);

  const detailWorkflow = $derived(detail ? workflows.find((w) => w.id === detail!.workflowId) : undefined);

  async function load() {
    try {
      const result = await api.get<PagedResult<WorkflowExecution>>(runsUrl());
      runs = result.data;
      total = result.totalCount;
      pages = Math.max(1, result.totalPages);
      loaded = true;
      failed = false;
    } catch (e) {
      failed = !loaded;
      notify.fail(e, 'executions');
    }
  }

  $effect(() => {
    listWorkflows()
      .then((list) => (workflows = list))
      .catch(() => []);
  });

  $effect(() => {
    api
      .get<WorkflowCatalog>('/api/workflows/catalog')
      .then((c) => (labels = Object.fromEntries(c.nodes.map((d) => [d.type, d.label]))))
      .catch(() => {});
  });

  $effect(() => {
    void paging.page;
    void paging.size;
    void sort.query;
    void workflowFilter;
    void statusFilter;
    void search;
    void hours;
    load();
  });

  $effect(() => {
    if (!runs.some((r) => r.status === 'Running' || r.status === 'Queued')) return;
    const timer = setInterval(load, 5000);
    return () => clearInterval(timer);
  });

  async function loadDetail() {
    const id = detailId;
    detail = null;
    detailFailed = false;
    if (!id) return;
    try {
      const run = await api.get<WorkflowExecution>(`/api/workflow-executions/${id}`);
      if (detailId === id) detail = run;
    } catch (e) {
      if (detailId !== id) return;
      detailFailed = true;
      notify.fail(e, 'execution');
    }
  }

  $effect(() => {
    loadDetail();
  });

  $effect(() => {
    if (detail?.status !== 'Running' && detail?.status !== 'Queued') return;
    const id = detail.id;
    const timer = setInterval(async () => {
      const next = await api.get<WorkflowExecution>(`/api/workflow-executions/${id}`).catch(() => null);
      if (next && detailId === id) detail = next;
    }, 2000);
    return () => clearInterval(timer);
  });

  let typing: ReturnType<typeof setTimeout>;
  function find(value: string) {
    clearTimeout(typing);
    typing = setTimeout(() => filter('search', value), 300);
  }
  $effect(() => () => clearTimeout(typing));

  function filter(key: string, value: string) {
    setQuery('page', null);
    setQuery(key, value || null);
  }

  function duration(run: WorkflowExecution): string {
    return run.completedAt ? formatDuration(Date.parse(run.completedAt) - Date.parse(run.startedAt)) : '';
  }

  function stepName(nodeId: string, workflow = detailWorkflow): string {
    const node = workflow?.nodes.find((n) => n.id === nodeId);
    return node && workflow ? stepTitle(workflow, node, labels[node.type] ?? node.type) : nodeId;
  }

  async function rerun() {
    if (!detailWorkflow || !detail) return;
    rerunning = true;
    try {
      const started = await runWorkflow(detailWorkflow, undefined, detail.id);
      if (started) navigate(`/executions/${started.id}`);
      await load();
    } catch (e) {
      notify.fail(e, `run-${detailWorkflow.id}`);
    } finally {
      rerunning = false;
    }
  }
</script>

<Page crumbs={[{ label: 'Overview' }, { label: 'Executions' }]} tabs={overviewTabs}>
  {#snippet actions()}
    <button type="button" class="btn ghost icon" aria-label="Refresh" {@attach tooltip(() => 'Refresh')} onclick={load}>
      <RefreshCw size={15} />
    </button>
  {/snippet}
  <div class="page-body">
    <div class="toolbar">
      <input
        type="search"
        placeholder="Search workflow or reason"
        aria-label="Search runs"
        value={search}
        oninput={(e) => find(e.currentTarget.value)}
      />
      <select aria-label="Workflow" value={workflowFilter} onchange={(e) => filter('workflow', e.currentTarget.value)}>
        <option value="">All workflows</option>
        {#each workflows as w (w.id)}<option value={w.id}>{w.name}</option>{/each}
      </select>
      <select aria-label="Status" value={statusFilter} onchange={(e) => filter('status', e.currentTarget.value)}>
        <option value="">All statuses</option>
        <option value="Success">Success</option>
        <option value="Failed">Failed</option>
        <option value="Queued">Queued</option>
        <option value="Running">Running</option>
        <option value="Waiting">Waiting</option>
      </select>
      <select aria-label="Started" value={hours} onchange={(e) => filter('hours', e.currentTarget.value)}>
        <option value="">Any time</option>
        <option value="1">Last hour</option>
        <option value="24">Last 24 hours</option>
        <option value="168">Last 7 days</option>
        <option value="720">Last 30 days</option>
      </select>
    </div>
    <div class="table-wrap">
      <table class="data">
        <thead>
          <tr>
            <th aria-sort={sort.aria('workflow')}>
              <SortButton {sort} key="workflow" label="Workflow" onsort={() => (paging.page = 1)} />
            </th><th aria-sort={sort.aria('trigger')}>
              <SortButton {sort} key="trigger" label="Trigger" onsort={() => (paging.page = 1)} />
            </th><th aria-sort={sort.aria('status')}>
              <SortButton {sort} key="status" label="Status" onsort={() => (paging.page = 1)} />
            </th><th class="secondary" aria-sort={sort.aria('reason')}>
              <SortButton {sort} key="reason" label="Reason" onsort={() => (paging.page = 1)} />
            </th><th aria-sort={sort.aria('started')}>
              <SortButton {sort} key="started" label="Started" onsort={() => (paging.page = 1)} />
            </th><th aria-sort={sort.aria('duration')}>
              <SortButton {sort} key="duration" label="Duration" onsort={() => (paging.page = 1)} />
            </th>
          </tr>
        </thead>
        <tbody>
          {#each runs as run (run.id)}
            <tr
              class={['clickable', { failed: run.status === 'Failed' }]}
              onclick={() => navigate(`/executions/${run.id}${location.search}`)}
            >
              <td class="name">
                <a class="strong" href="/executions/{run.id}{location.search}">{run.workflowName ?? 'Deleted workflow'}</a>
              </td>
              <td>
                {stepName(
                  run.triggerNodeId,
                  workflows.find((w) => w.id === run.workflowId),
                )}
              </td>
              <td>
                <span {@attach tooltip(() => run.errorMessage)}>
                  <StatusMark kind={statusKind(shownStatus(run))} label={statusLabel(shownStatus(run))} />
                </span>
              </td>
              <td class="muted trunc secondary" {@attach tooltip(() => run.errorMessage)}>
                {run.errorMessage?.split('\n')[0] ?? (run.status === 'Failed' ? 'No error message recorded' : '')}
              </td>
              <td><span {@attach tooltip(() => formatDateTime(run.startedAt))}>{formatRelative(run.startedAt)}</span></td>
              <td class="num">{duration(run)}</td>
            </tr>
          {:else}
            <tr>
              <td colspan="6" class="empty">
                {#if failed}<RetryLoad what="runs" onretry={load} />
                {:else if !loaded}Loading runs
                {:else if workflowFilter || statusFilter || search || hours}No run matches the filters.
                {:else}
                  <div class="empty-state">
                    <StrokeBackground subtle />
                    <h2>No runs</h2>
                    <p>Runs from the editor, schedules, webhooks and queues are listed here.</p>
                    <button type="button" class="btn primary" onclick={() => navigate('/workflows')}>Open workflows</button>
                  </div>
                {/if}
              </td>
            </tr>
          {/each}
        </tbody>
      </table>
    </div>
    <Pager bind:page={paging.page} bind:pageSize={paging.size} {total} {pages} />
  </div>
</Page>

{#if detailId}
  <Sheet title={detail?.workflowName ?? 'Run'} onclose={() => navigate(`/executions${location.search}`)}>
    {#if detail}
      <dl class="facts">
        <dt>Status</dt>
        <dd><StatusMark kind={statusKind(shownStatus(detail))} label={statusLabel(shownStatus(detail))} /></dd>
        <dt>Trigger</dt>
        <dd>{stepName(detail.triggerNodeId)}</dd>
        <dt>Started</dt>
        <dd>{formatDateTime(detail.startedAt)}</dd>
        <dt>Duration</dt>
        <dd class="num">{duration(detail)}</dd>
      </dl>
      {#if detail.errorMessage}<pre class={['error', { warn: detail.status !== 'Failed' }]}>{detail.errorMessage}</pre>{/if}
      {#if detail.hasRequest}
        <h3>Request</h3>
        <RequestView runId={detail.id} />
        <h3>Steps</h3>
      {/if}
      <div class="table-wrap">
        <table class="data">
          <thead><tr><th>Step</th><th>Status</th><th>Rows out</th><th>Pass</th></tr></thead>
          <tbody>
            {#each detail.nodes as step (step.id)}
              <tr>
                <td>{stepName(step.nodeId)}</td>
                <td>
                  <span {@attach tooltip(() => step.errorMessage)}>
                    <StatusMark kind={statusKind(step.status)} label={statusLabel(step.status)} />
                  </span>
                </td>
                <td class="num">{step.rowCount}</td>
                <td class="num">{step.iteration + 1}</td>
              </tr>
            {/each}
          </tbody>
        </table>
      </div>
    {:else if detailFailed}<RetryLoad what="run" onretry={loadDetail} />
    {:else}
      <p class="muted">Loading run</p>
    {/if}
    {#snippet footer()}
      {#if isAdmin() && detailId}
        <a class="btn" href="/admin/logs?execution={detailId}">System logs</a>
      {/if}
      <button
        type="button"
        class={['btn', { primary: detail?.status === 'Failed' }]}
        disabled={!detailWorkflow}
        onclick={() => navigate(`/workflows/${detail!.workflowId}?run=${detail!.id}`)}
      >
        <Pencil size={14} />Open in editor
      </button>
      {#if detail?.status === 'Running'}
        <button type="button" class="btn danger" onclick={() => stopRun(detail!.id).catch((e) => notify.fail(e, 'execution'))}>
          <Square size={14} />Stop
        </button>
      {:else}
        <button
          type="button"
          class={['btn', { primary: detail?.status !== 'Failed' }]}
          aria-busy={rerunning}
          disabled={!detailWorkflow || rerunning}
          onclick={rerun}
        >
          <Play size={14} />Run again
        </button>
      {/if}
    {/snippet}
  </Sheet>
{/if}

<style>
  .toolbar select {
    max-width: 200px;
  }
  .strong {
    font-weight: 500;
    color: var(--ink);
    text-decoration: none;
  }
  .facts {
    display: grid;
    grid-template-columns: max-content 1fr;
    gap: 8px 16px;
    margin: 0 0 16px;
  }
  .facts dt {
    color: var(--muted);
  }
  .facts dd {
    margin: 0;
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
