<script lang="ts">
  import { Copy, RefreshCw } from '@lucide/svelte';
  import Pager from '../Pager.svelte';
  import LogLevel from './LogLevel.svelte';
  import { adminLog } from '../../lib/adminLog.svelte';
  import { formatNumber } from '../../lib/format';
  import { copyText } from '../../lib/notify';
  import { urlPaging } from '../../lib/paging.svelte';
  import { queryString } from '../../lib/query';
  import { tooltip } from '../../lib/tooltip';
  import type { ApplicationLogPage } from '../../models/ApplicationLogPage';
  import type { LogEntry } from '../../models/LogEntry';

  const paging = urlPaging(100);
  let search = $state('');
  let term = $state('');
  let level = $state('');
  let live = $state(false);
  const query = $derived(queryString({ page: paging.page, pageSize: paging.size, level, search: term }));
  const logs = adminLog<ApplicationLogPage>(
    'logs',
    () => query,
    () => live,
  );
  const result = $derived(logs.page);
  const entries = $derived(logs.failed ? [] : (result?.data ?? []));
  const codes: Record<string, string> = { FTL: 'Fatal', ERR: 'Error', WRN: 'Warning', INF: 'Information', DBG: 'Debug', VRB: 'Verbose' };
  const severityOf = (entry: LogEntry) => entry.severity ?? codes[entry.level ?? ''] ?? entry.level ?? 'Unknown';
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
    paging.page = 1;
  }

  function copy(log: LogEntry) {
    const header = [log.timestamp, log.level && `[${log.level}]`, log.message].filter(Boolean).join(' ');
    return copyText(log.details ? `${header}\n${log.details}` : header);
  }
</script>

<div class="toolbar">
  <input type="search" placeholder="Search messages and details" aria-label="Search logs" bind:value={search} />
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
</div>

<div class="table-wrap">
  <table class="data logs" aria-label="Application logs" aria-busy={logs.busy}>
    <thead>
      <tr>
        <th class="time">Server time</th>
        <th class="severity">Level</th>
        <th>
          Message {#if result?.fileName}<span class="file">{result.fileName}</span>{/if}
        </th>
        <th class="copy"><span class="sr">Copy</span></th>
      </tr>
    </thead>
    <tbody>
      {#each entries as entry, index (`${result?.fileName}-${entry.line ?? index}`)}
        {const severity = $derived(severityOf(entry))}
        <tr class={{ failed: severity === 'Error' || severity === 'Fatal' }}>
          <td class="time"><span {@attach tooltip(() => entry.timestamp)}>{entry.timestamp?.slice(0, 19) ?? 'Unknown'}</span></td>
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
          <td colspan="4" class="empty">
            {#if logs.busy || (!logs.failed && !result)}Loading logs
            {:else if logs.failed}Logs unavailable
            {:else if level || term}No entries match these filters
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
  th.copy {
    width: 54px;
  }
  td.copy .btn {
    min-height: 0;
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
