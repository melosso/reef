<script lang="ts">
  import SortButton from '../SortButton.svelte';
  import { sorting } from '../../lib/sorting.svelte';
  import { RefreshCw } from '@lucide/svelte';
  import Pager from '../Pager.svelte';
  import { adminLog } from '../../lib/adminLog.svelte';
  import type { AuditPage } from '../../models/AuditPage';
  import { queryString } from '../../lib/query';
  import { urlPaging } from '../../lib/paging.svelte';
  import { formatCode, formatMoment } from '../../lib/format';

  const paging = urlPaging(50);
  const sort = sorting('audit');
  let entityType = $state('');
  let action = $state('');
  let username = $state('');
  let expanded = $state<string | null>(null);
  const audit = adminLog<AuditPage>('audit-logs', () =>
    queryString({
      page: paging.page,
      pageSize: paging.size,
      entityType,
      action,
      username,
      ...sort.query,
    }),
  );
  const result = $derived(audit.page);
  const entries = $derived(audit.failed ? [] : (result?.data ?? []));

  function changes(value: string) {
    try {
      return JSON.stringify(JSON.parse(value), null, 2);
    } catch {
      return value;
    }
  }
</script>

<div class="toolbar">
  <select aria-label="Entity type" bind:value={entityType} onchange={() => (paging.page = 1)}>
    <option value="">All entity types</option>
    {#each result?.entityTypes ?? [] as type (type)}<option value={type}>{formatCode(type)}</option>{/each}
  </select>
  <select aria-label="Action" bind:value={action} onchange={() => (paging.page = 1)}>
    <option value="">All actions</option>
    {#each result?.actions ?? [] as a (a)}<option value={a}>{formatCode(a)}</option>{/each}
  </select>
  <input
    type="search"
    aria-label="Username"
    placeholder="Exact username"
    value={username}
    onchange={(e) => {
      username = e.currentTarget.value.trim();
      paging.page = 1;
    }}
  />
  <span class="spacer"></span>
  <button type="button" class="btn" disabled={audit.busy} onclick={audit.refresh}><RefreshCw size={14} />Refresh</button>
</div>
<div class="table-wrap">
  <table class="data" aria-label="Audit log" aria-busy={audit.busy}>
    <thead>
      <tr>
        <th aria-sort={sort.aria('time')}><SortButton {sort} key="time" label="Time" onsort={() => (paging.page = 1)} /></th><th
          aria-sort={sort.aria('action')}
        >
          <SortButton {sort} key="action" label="Action" onsort={() => (paging.page = 1)} />
        </th><th aria-sort={sort.aria('entity')}><SortButton {sort} key="entity" label="Entity" onsort={() => (paging.page = 1)} /></th><th
          aria-sort={sort.aria('user')}
        >
          <SortButton {sort} key="user" label="Performed by" onsort={() => (paging.page = 1)} />
        </th><th aria-sort={sort.aria('changes')}><SortButton {sort} key="changes" label="Changes" onsort={() => (paging.page = 1)} /></th>
      </tr>
    </thead>
    <tbody>
      {#each entries as entry (entry.id)}
        <tr>
          <td class="time">{formatMoment(entry.timestamp)}</td>
          <td class="action">{formatCode(entry.action)}</td>
          <td class="entity">
            {formatCode(entry.entityType)}
            {entry.entityName ?? ''}
            {#if entry.entityCode || entry.entityId}<div class="muted small identifier">{entry.entityCode || entry.entityId}</div>{/if}
          </td>
          <td>
            {entry.performedBy}{#if entry.ipAddress}<div class="muted small">{entry.ipAddress}</div>{/if}
          </td>
          <td>
            {#if entry.changes}
              <button
                type="button"
                class="link"
                aria-expanded={expanded === entry.id}
                onclick={() => (expanded = expanded === entry.id ? null : entry.id)}
              >
                {expanded === entry.id ? 'Hide' : 'Show'} <span class="sr">changes</span>
              </button>
            {:else}<span class="muted">—</span>{/if}
          </td>
        </tr>
        {#if entry.changes && expanded === entry.id}
          <tr><td colspan="5"><pre class="code plain">{changes(entry.changes)}</pre></td></tr>
        {/if}
      {:else}
        <tr>
          <td colspan="5" class="empty">
            {audit.busy
              ? 'Loading audit log'
              : audit.failed
                ? 'Audit log unavailable'
                : entityType || action || username
                  ? 'No entries match these filters'
                  : 'No audit entries'}
          </td>
        </tr>
      {/each}
    </tbody>
  </table>
</div>
<Pager bind:page={paging.page} bind:pageSize={paging.size} total={result?.totalCount ?? 0} pages={result?.totalPages ?? 1} />

<style>
  .small {
    font-size: 12px;
  }
  .action {
    font-weight: 500;
  }
  td:is(.action, .entity) {
    overflow-wrap: break-word !important;
  }
  @media (max-width: 1060px) {
    .identifier {
      max-width: 24vw;
    }
    .action,
    .time {
      min-width: 84px;
    }
    .toolbar input[type='search'] {
      flex: 1;
    }
    .spacer {
      display: none;
    }
  }
</style>
