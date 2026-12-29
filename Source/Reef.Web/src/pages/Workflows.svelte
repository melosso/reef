<script lang="ts">
  import RetryLoad from '../components/RetryLoad.svelte';
  import { peek } from '../lib/responseCache';
  import { overviewTabs } from '../lib/nav';
  import { Play, Plus } from '@lucide/svelte';
  import StrokeBackground from '../components/StrokeBackground.svelte';
  import Page from '../components/Page.svelte';
  import Pager from '../components/Pager.svelte';
  import { urlPaging } from '../lib/paging.svelte';
  import SortButton from '../components/SortButton.svelte';
  import { sorting } from '../lib/sorting.svelte';
  import StatusMark from '../components/StatusMark.svelte';
  import { api } from '../lib/api';
  import { confirm } from '../lib/confirm.svelte';
  import { formatDateTime, formatRelative } from '../lib/format';
  import { notify } from '../lib/notify';
  import { navigate, route } from '../lib/router.svelte';
  import { tooltip } from '../lib/tooltip';
  import type { Workflow } from '../models/Workflow';
  import { forget } from '../lib/recent.svelte';
  import { refreshRuns, runs } from '../lib/runs.svelte';
  import { shownStatus } from '../lib/runOutcome';
  import { statusKind, statusLabel } from '../lib/status';
  import { listWorkflows, runWorkflow, setWorkflowActive, triggerHint } from '../lib/workflows';

  const TRIGGERS: Record<string, string> = { manual: 'Manual', schedule: 'Schedule', webhook: 'Webhook', queue: 'Message queue' };

  let workflows = $state<Workflow[]>(peek('/api/workflows') ?? []);
  const lastRuns = $derived(runs.latest);
  let loaded = $state(peek('/api/workflows') !== undefined);
  let failed = $state(false);
  let search = $state('');
  let busy = $state<string | null>(null);

  async function load() {
    try {
      [workflows] = await Promise.all([listWorkflows(), refreshRuns().catch(() => {})]);
      loaded = true;
      failed = false;
    } catch (e) {
      failed = !loaded;
      notify.fail(e, 'workflows');
    }
  }

  $effect(() => {
    load();
  });

  let selected = $state<string[]>([]);

  function toggle(id: string) {
    selected = selected.includes(id) ? selected.filter((s) => s !== id) : [...selected, id];
  }

  async function setActive(active: boolean) {
    busy = 'bulk';
    const verb = active ? 'turned on' : 'turned off';
    const results = await Promise.allSettled(chosen.filter((w) => w.active !== active).map((w) => setWorkflowActive(w, active)));
    const failed = results.filter((r) => r.status === 'rejected').length;
    if (failed) notify.error(`${failed} ${failed === 1 ? 'workflow' : 'workflows'} could not be ${verb}`, { key: 'bulk' });
    else notify.success(`${results.length} ${results.length === 1 ? 'workflow' : 'workflows'} ${verb}`, { key: 'bulk' });
    selected = [];
    busy = null;
    await load();
  }

  async function removeChosen() {
    const count = chosen.length;
    const names = chosen.slice(0, 5).map((w) => w.name);
    if (count > names.length) names.push(`${count - names.length} more`);
    const ok = await confirm({
      title: `Delete ${count} ${count === 1 ? 'workflow' : 'workflows'}?`,
      message: `${names.join(', ')}. The run history and Smart Sync state are deleted too.`,
      confirm: 'Delete',
      danger: true,
    });
    if (!ok) return;
    busy = 'bulk';
    const results = await Promise.allSettled(chosen.map((w) => api.del(`/api/workflows/${w.id}`).then(() => forget(w.id!))));
    const failed = results.filter((r) => r.status === 'rejected').length;
    if (failed) notify.error(`${failed} ${failed === 1 ? 'workflow' : 'workflows'} could not be deleted`, { key: 'bulk' });
    else notify.success(`${count} ${count === 1 ? 'workflow' : 'workflows'} deleted`, { key: 'bulk' });
    selected = [];
    busy = null;
    await load();
  }

  let statusFilter = $state(route.query.get('last') ?? '');
  const sort = sorting('workflows');
  const lastStatus = (w: Workflow) => lastRuns[w.id!]?.status ?? 'Never';
  const visible = $derived.by(() => {
    const term = search.trim().toLowerCase();
    const list = workflows.filter((w) => w.name.toLowerCase().includes(term) && (!statusFilter || lastStatus(w) === statusFilter));
    return sort.apply(list, {
      name: (w) => w.name,
      triggers: (w) => (triggers(w) === 'None' ? null : triggers(w)),
      steps: (w) => w.nodes.length,
      run: (w) => lastRuns[w.id!]?.startedAt,
      updated: (w) => w.updatedAt,
      status: (w) => Number(!w.active),
    });
  });
  const chosen = $derived(visible.filter((w) => selected.includes(w.id!)));
  const paging = urlPaging(50);
  const pages = $derived(Math.max(1, Math.ceil(visible.length / paging.size)));
  const rows = $derived(visible.slice((Math.min(paging.page, pages) - 1) * paging.size, Math.min(paging.page, pages) * paging.size));
  const allVisible = $derived(rows.length > 0 && rows.every((w) => selected.includes(w.id!)));

  function selectPage() {
    selected = [...new Set([...selected, ...rows.map((w) => w.id!)])];
  }

  function triggers(w: Workflow): string {
    return [...new Set(w.nodes.filter((n) => TRIGGERS[n.type]).map((n) => TRIGGERS[n.type]))].join(', ') || 'None';
  }

  async function run(w: Workflow) {
    busy = w.id!;
    try {
      await runWorkflow(w);
    } catch (e) {
      notify.fail(e, `run-${w.id}`);
    } finally {
      busy = null;
    }
  }
</script>

<Page crumbs={[{ label: 'Overview' }, { label: 'Workflows' }]} tabs={overviewTabs}>
  {#snippet actions()}
    <button type="button" class="btn primary" onclick={() => navigate('/workflows/new')}><Plus size={15} />New workflow</button>
  {/snippet}
  <div class="page-body">
    <div class="toolbar">
      <input type="search" placeholder="Search name" aria-label="Search workflows" bind:value={search} oninput={() => (paging.page = 1)} />
      <select aria-label="Last run" bind:value={statusFilter} onchange={() => (paging.page = 1)}>
        <option value="">All last runs</option>
        <option value="Success">Success</option>
        <option value="Failed">Failed</option>
        <option value="Never">Never run</option>
      </select>
      {#if chosen.length}
        {#if chosen.some((w) => !w.active)}
          <button type="button" class="btn" disabled={busy === 'bulk'} onclick={() => setActive(true)}>Turn on</button>
        {/if}
        {#if chosen.some((w) => w.active)}
          <button type="button" class="btn" disabled={busy === 'bulk'} onclick={() => setActive(false)}>Turn off</button>
        {/if}
        <button type="button" class="btn danger" disabled={busy === 'bulk'} onclick={removeChosen}>Delete</button>
        <span class="muted"><span class="num">{chosen.length}</span> selected</span>
      {/if}
      <span class="spacer"></span>
      {#if rows.length > 1 && !allVisible}
        <button type="button" class="link" disabled={busy === 'bulk'} onclick={selectPage}>Select page</button>
      {/if}
      {#if chosen.length}
        <button type="button" class="link" disabled={busy === 'bulk'} onclick={() => (selected = [])}>Clear selection</button>
      {/if}
      {#if visible.length < workflows.length}<span class="muted">
          <span class="num">{visible.length}</span> of <span class="num">{workflows.length}</span>
        </span>{/if}
    </div>
    <div class="table-wrap">
      <table class="data">
        <thead>
          <tr>
            <th class="sel" scope="col">Select</th>
            <th aria-sort={sort.aria('name')}><SortButton {sort} key="name" label="Name" /></th><th aria-sort={sort.aria('triggers')}>
              <SortButton {sort} key="triggers" label="Triggers" />
            </th><th aria-sort={sort.aria('run')}>
              <SortButton {sort} key="run" label="Last run" />
            </th><th class="secondary" aria-sort={sort.aria('updated')}><SortButton {sort} key="updated" label="Updated" /></th><th
              aria-sort={sort.aria('status')}
            >
              <SortButton {sort} key="status" label="Status" />
            </th><th>
              <span class="sr">Actions</span>
            </th>
          </tr>
        </thead>
        <tbody>
          {#each rows as w (w.id)}
            <tr
              class={['clickable', { failed: lastStatus(w) === 'Failed', inactive: !w.active }]}
              onclick={(e) => {
                if (!(e.target as Element).closest('button, input, label, a')) navigate(`/workflows/${w.id}`);
              }}
            >
              <td class="sel">
                <label>
                  <input type="checkbox" aria-label="Select {w.name}" checked={selected.includes(w.id!)} onchange={() => toggle(w.id!)} />
                </label>
              </td>
              <td class="strong name"><a class="run" href="/workflows/{w.id}" {@attach tooltip(() => w.name)}>{w.name}</a></td>
              <td class="nowrap">{triggers(w)}</td>
              <td>
                {#if runs.started.includes(w.id!) && lastStatus(w) !== 'Running'}
                  <StatusMark kind="run" label="Running" />
                {:else if lastRuns[w.id!]}
                  {const run = $derived(lastRuns[w.id!])}
                  <a class="run" href="/executions/{run.id}" {@attach tooltip(() => run.errorMessage ?? formatDateTime(run.startedAt))}>
                    <StatusMark
                      kind={statusKind(shownStatus(run))}
                      label="{statusLabel(shownStatus(run))} {formatRelative(run.startedAt)}"
                    />
                  </a>
                {:else}<span class="muted">Never</span>{/if}
              </td>
              <td class="secondary"><span {@attach tooltip(() => formatDateTime(w.updatedAt))}>{formatRelative(w.updatedAt)}</span></td>
              <td>
                <span {@attach tooltip(() => triggerHint(w))}>
                  <StatusMark kind={w.active ? 'on' : 'off'} label={w.active ? 'On' : 'Off'} />
                </span>
              </td>
              <td class="actions">
                <button
                  type="button"
                  class="btn ghost icon"
                  aria-label="Run {w.name}"
                  aria-busy={busy === w.id}
                  disabled={busy === w.id}
                  {@attach tooltip(() => 'Run from the manual trigger')}
                  onclick={() => run(w)}
                >
                  <Play size={15} />
                </button>
              </td>
            </tr>
          {:else}
            <tr>
              <td colspan="8" class="empty">
                {#if failed}<RetryLoad what="workflows" onretry={load} />
                {:else if !loaded}Loading workflows
                {:else if workflows.length === 0}
                  <div class="empty-state">
                    <StrokeBackground subtle />
                    <h2>No workflows</h2>
                    <p>A workflow connects triggers, queries, transforms and deliveries on one canvas.</p>
                    <button type="button" class="btn primary" onclick={() => navigate('/workflows/new')}>New workflow</button>
                  </div>
                {:else}No workflow matches the filters.{/if}
              </td>
            </tr>
          {/each}
        </tbody>
      </table>
    </div>
    {#if visible.length > 50}
      <Pager bind:page={paging.page} bind:pageSize={paging.size} total={visible.length} {pages} sizes={[50, 100, 250]} />
    {/if}
  </div>
</Page>

<style>
  .sel {
    width: 1%;
    text-align: center;
  }
  td.sel {
    position: relative;
  }
  .sel label {
    position: absolute;
    inset: 0;
    margin: 0;
    display: grid;
    place-items: center;
    cursor: pointer;
  }
  .inactive td {
    color: var(--muted);
  }
  .nowrap {
    white-space: nowrap;
  }
  .run {
    color: var(--ink);
    text-decoration: none;
  }
  .run:hover {
    text-decoration: underline;
  }
</style>
