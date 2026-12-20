<script lang="ts">
  import { api } from '../lib/api';
  import { formatDateTime, formatNumber, formatRelative } from '../lib/format';
  import { cachedInboxCount, inboxCount } from '../lib/inboxCount';
  import { peek } from '../lib/responseCache';
  import { tooltip } from '../lib/tooltip';
  import type { DashboardAttention } from '../models/DashboardAttention';

  const ATTENTION = '/api/dashboard/attention';

  let attention = $state(peek<DashboardAttention>(ATTENTION) ?? null);
  let approvals = $state(cachedInboxCount());

  $effect(() => {
    api
      .get<DashboardAttention>(ATTENTION)
      .then((a) => (attention = a))
      .catch(() => {});
    inboxCount()
      .then((n) => (approvals = n))
      .catch(() => {});
  });

  const runs = $derived(attention?.last24h.runs ?? 0);
  const failed = $derived(attention?.last24h.failed ?? 0);
  const next = $derived(
    [...(attention?.upNextWorkflows ?? []), ...(attention?.upNext ?? [])]
      .map((n) => n.nextRunTime)
      .sort((a, b) => Date.parse(a) - Date.parse(b))[0],
  );
</script>

<dl class="stats" aria-label="Last 24 hours">
  <div {@attach tooltip(() => 'Runs started in the last 24 hours')}>
    <dt>Runs</dt>
    <dd>{attention ? formatNumber(runs) : ''}</dd>
  </div>
  <div {@attach tooltip(() => 'Failed runs in the last 24 hours')}>
    <dt>Failed</dt>
    <dd class={{ err: failed > 0 }}><a href="/executions?status=Failed">{attention ? formatNumber(failed) : ''}</a></dd>
  </div>
  <div {@attach tooltip(() => 'Share of runs that failed in the last 24 hours')}>
    <dt>Failure rate</dt>
    <dd>{attention ? (runs ? `${((failed / runs) * 100).toFixed(1)}%` : '0%') : ''}</dd>
  </div>
  <div {@attach tooltip(() => (next ? formatDateTime(next) : 'Nothing scheduled in the next 24 hours'))}>
    <dt>Next run</dt>
    <dd>{attention ? (next ? formatRelative(next) : 'None') : ''}</dd>
  </div>
  <div {@attach tooltip(() => 'Emails waiting for approval')}>
    <dt>Inbox</dt>
    <dd class={{ warn: approvals > 0 }}><a href="/inbox">{formatNumber(approvals)}</a></dd>
  </div>
</dl>

<style>
  .stats {
    display: grid;
    grid-template-columns: repeat(5, minmax(0, 1fr));
    margin: 0;
    border: 1px solid var(--line);
    border-radius: var(--radius);
    background: var(--surface);
  }
  .stats > * {
    display: flex;
    flex-direction: column;
    gap: 6px;
    padding: 14px 18px;
  }
  .stats > * + * {
    border-left: 1px solid var(--line);
  }
  dd a {
    color: inherit;
    text-decoration: none;
  }
  dd a:hover {
    text-decoration: underline;
    text-underline-offset: 3px;
  }
  dt {
    font-size: 13px;
    color: var(--muted);
  }
  dd {
    margin: 0;
    min-height: 28px;
    font-size: 22px;
    font-weight: 500;
    font-variant-numeric: tabular-nums;
    color: var(--ink);
  }
  .err {
    color: var(--err);
  }
  .warn {
    color: var(--warn);
  }
</style>
