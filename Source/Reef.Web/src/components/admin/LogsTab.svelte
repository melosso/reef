<script lang="ts">
  import { Copy, RefreshCw } from '@lucide/svelte';
  import Pager from '../Pager.svelte';
  import LogLevel from './LogLevel.svelte';
  import { adminLog } from '../../lib/adminLog.svelte';
  import { formatMoment, formatNumber } from '../../lib/format';
  import { route, setQuery } from '../../lib/router.svelte';
  import { api } from '../../lib/api';
  import type { Workflow } from '../../models/Workflow';
  import { copyText, notify } from '../../lib/notify';
  import { urlPaging } from '../../lib/paging.svelte';
  import { queryString } from '../../lib/query';
  import { tooltip } from '../../lib/tooltip';
  import type { ApplicationLogPage } from '../../models/ApplicationLogPage';
  import type { LogEntry } from '../../models/LogEntry';

  const paging = urlPaging(100);
  let search = $state('');
  let term = $state('');
  let level = $state('');
  let above = $state(false);
  let live = $state(false);
  const executionId = $derived(route.query.get('execution'));
  const workflowId = $derived(route.query.get('workflow'));
  const hours = $derived(route.query.get('hours') ?? (executionId || workflowId ? '0' : ''));
  let workflows = $state.raw<Workflow[]>([]);
  let loading = false;
  const query = $derived(
    queryString({
      page: paging.page,
      pageSize: paging.size,
      level: above ? null : level,
      minimumLevel: above ? level : null,
      search: term,
      hours,
      workflow: workflowId,
      execution: executionId,
    }),
  );

  async function loadWorkflows() {
    if (loading || workflows.length) return;
    loading = true;
    try {
      workflows = await api.get<Workflow[]>('/api/workflows');
    } catch (error) {
      notify.fail(error, 'workflows');
    } finally {
      loading = false;
    }
  }

  function filter(key: string, value: string) {
    paging.page = 1;
    setQuery(key, value || null);
  }
  const logs = adminLog<ApplicationLogPage>(
    'logs',
    () => query,
    () => live,
  );
  const result = $derived(logs.page);
  const entries = $derived(logs.failed ? [] : (result?.data ?? []));
  const codes: Record<string, string> = { FTL: 'Fatal', ERR: 'Error', WRN: 'Warning', INF: 'Information', DBG: 'Debug', VRB: 'Verbose' };
  const severityOf = (entry: LogEntry) => entry.severity ?? codes[entry.level ?? ''] ?? entry.level ?? 'Unknown';
  // Older log lines have no offset and stay in server time
  const shownTime = (time: string | null) =>
    /(Z|[+-]\d\d:?\d\d)$/i.test(time ?? '') ? formatMoment(time) : (time?.slice(0, 19).replace('T', ' ') ?? 'Unknown');
  const counts = $derived.by(() => {
    if (result?.counts) return result.counts;
    const totals: Record<string, number> = {};
    for (const entry of entries) {
      const severity = severityOf(entry);
      totals[severity] = (totals[severity] ?? 0) + 1;
    }
    return totals;
  });
  const all = $derived(Object.values(counts).reduce((sum, n) => sum + n, 0));
  const levels = ['Fatal', 'Error', 'Warning', 'Information', 'Debug', 'Verbose'];

  $effect(() => {
    const value = search.trim();
    if (value === term) return;
    const timer = setTimeout(() => {
      paging.page = 1;
      term = value;
    }, 300);
    return () => clearTimeout(timer);
  });

  function selectLevel(value: string) {
    level = value;
    if (!value) above = false;
    paging.page = 1;
  }

  function copy(log: LogEntry) {
    const header = [log.timestamp, log.level && `[${log.level}]`, log.message].filter(Boolean).join(' ');
    return copyText(log.details ? `${header}\n${log.details}` : header);
  }
</script>

<div class="toolbar">
  <select aria-label="Log history" value={hours} onchange={(e) => filter('hours', e.currentTarget.value)}>
    {#if !executionId && !workflowId}<option value="">Latest file</option>{/if}
    <option value="1">Last hour</option>
    <option value="24">Last 24 hours</option>
    <option value="168">Last 7 days</option>
    <option value="0">All retained logs</option>
  </select>
  {#if executionId}
    <button class="btn" type="button" onclick={() => filter('execution', '')} {@attach tooltip(() => executionId)}>Clear run filter</button>
  {:else}
    <select
      aria-label="Filter by workflow"
      value={workflowId ?? ''}
      onpointerenter={loadWorkflows}
      onfocus={loadWorkflows}
      onchange={(e) => filter('workflow', e.currentTarget.value)}
    >
      <option value="">All workflows</option>
      {#if workflowId && !workflows.some((w) => w.id === workflowId)}<option value={workflowId}>{workflowId}</option>{/if}
      {#each workflows as workflow (workflow.id)}
        <option value={workflow.id}>{workflow.name}</option>
      {/each}
    </select>
  {/if}
  <input type="search" placeholder="Search logs" aria-label="Search logs" bind:value={search} />
  <span class="spacer"></span>
  {#if logs.failed}<span class="error" role="status">Refresh failed</span>
  {:else if logs.updated}<span class="muted updated">Updated {logs.updated}</span>{/if}
  <label class="check"><input type="checkbox" role="switch" bind:checked={live} /><span>Auto-refresh (5s)</span></label>
  <button type="button" class="btn" disabled={logs.busy} onclick={logs.refresh}><RefreshCw size={14} />Refresh</button>
</div>

<div class="tabs levels" role="group" aria-label="Filter by severity">
  <button type="button" aria-pressed={!level} onclick={() => selectLevel('')}>All <span>{formatNumber(all)}</span></button>
  {#each levels as name (name)}
    {#if name !== 'Verbose' || counts[name] || level === name}
      <button type="button" aria-pressed={level === name} onclick={() => selectLevel(name)}>
        <LogLevel level={name} /> <span>{formatNumber(counts[name] ?? 0)}</span>
      </button>
    {/if}
  {/each}
  {#if level}
    <label class="check"><input type="checkbox" bind:checked={above} onchange={() => (paging.page = 1)} />And above</label>
  {/if}
</div>

<div class="table-wrap">
  <table class="data logs" aria-label="Application logs" aria-busy={logs.busy}>
    <thead>
      <tr>
        <th class="time">Time</th>
        <th class="severity">Level</th>
        <th>
          Message {#if result?.fileName}<span class="file">{result.fileName}</span>{/if}
        </th>
        <th class="run"><span class="sr">Execution</span></th>
        <th class="copy"><span class="sr">Copy</span></th>
      </tr>
    </thead>
    <tbody>
      {#each entries as entry, index (`${entry.fileName ?? result?.fileName}-${entry.line ?? index}`)}
        {const severity = $derived(severityOf(entry))}
        <tr class={{ failed: severity === 'Error' || severity === 'Fatal' }}>
          <td class="time">
            <span {@attach tooltip(() => entry.timestamp)}>{shownTime(entry.timestamp)}</span>
          </td>
          <td><LogLevel level={severity} /></td>
          <td>
            {#if entry.details || entry.message.length > 180}
              <details>
                <summary><span>{entry.message || 'Show details'}</span></summary>
                {#if entry.details}<pre class="code plain">{entry.details}</pre>{/if}
              </details>
            {:else}
              {entry.message}
            {/if}
          </td>
          <td class="run">
            {#if entry.executionId}
              <a href="/executions/{entry.executionId}" {@attach tooltip(() => entry.nodeId ?? entry.executionId)}>View run</a>
            {/if}
          </td>
          <td class="copy">
            <button
              type="button"
              class="btn ghost icon"
              aria-label="Copy log entry"
              {@attach tooltip(() => 'Copy log entry')}
              onclick={() => copy(entry)}
            >
              <Copy size={14} />
            </button>
          </td>
        </tr>
      {:else}
        <tr>
          <td colspan="5" class="empty">
            {#if logs.busy || (!logs.failed && !result)}Loading logs
            {:else if logs.failed}Logs unavailable
            {:else if level || term || hours || executionId || workflowId}No entries match these filters
            {:else if result?.fileName === null}No application log file found
            {:else}No log entries{/if}
          </td>
        </tr>
      {/each}
    </tbody>
  </table>
</div>
<Pager
  bind:page={paging.page}
  bind:pageSize={paging.size}
  total={result?.totalCount ?? 0}
  pages={result?.totalPages ?? 1}
  sizes={[50, 100, 250]}
/>

<style>
  .levels {
    flex-wrap: wrap;
    row-gap: 0;
  }
  .levels label {
    align-self: center;
  }
  .levels button {
    display: inline-flex;
    gap: 6px;
    align-items: center;
    font-variant-numeric: tabular-nums;
  }
  .levels button[aria-pressed='true'],
  .levels button:hover {
    color: var(--accent-ink);
    border-color: var(--accent);
  }
  .error {
    color: var(--err);
  }
  .logs {
    table-layout: fixed;
  }
  th.time {
    width: 178px;
  }
  th.severity {
    width: 126px;
  }
  th.run {
    width: 90px;
  }
  .toolbar {
    flex-wrap: wrap;
  }
  .toolbar select {
    max-width: 190px;
  }
  th.copy {
    width: 54px;
  }
  td.copy .btn {
    min-height: 24px;
    padding: 3px;
    color: var(--muted);
  }
  .file {
    margin-left: 12px;
    font-weight: 400;
  }
  summary {
    cursor: pointer;
  }
  summary::marker {
    color: var(--muted);
  }
  details:not([open]) summary span {
    display: inline-block;
    max-width: calc(100% - 24px);
    vertical-align: middle;
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }
  pre {
    margin-top: 8px;
  }
  @media (max-width: 1060px) {
    th.time {
      width: 110px;
    }
    td.time span {
      white-space: normal;
    }
    th.severity {
      width: 114px;
    }
    .toolbar input[type='search'] {
      flex: 1;
    }
    .spacer,
    .updated,
    .file {
      display: none;
    }
    .levels {
      column-gap: 10px;
      font-size: 12px;
    }
  }
</style>
