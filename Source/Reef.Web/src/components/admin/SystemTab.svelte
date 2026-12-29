<script lang="ts">
  import RetryLoad from '../RetryLoad.svelte';
  import StatusMark from '../StatusMark.svelte';
  import { notify } from '../../lib/notify';
  import { api } from '../../lib/api';
  import type { AdminMetrics } from '../../models/AdminMetrics';
  import type { GitHubRelease } from '../../models/GitHubRelease';
  import type { SystemInfo } from '../../models/SystemInfo';
  import type { VersionInfo } from '../../models/VersionInfo';
  import { formatDateTime, formatDuration, formatNumber } from '../../lib/format';

  let info = $state<SystemInfo | null>(null);
  let version = $state('');
  let latest = $state<{ tag: string; url: string } | null>(null);
  let metrics = $state<AdminMetrics | null>(null);
  const storage = $derived(metrics?.system);
  const threshold = $derived(storage?.databaseSizeThresholdMb);
  const size = $derived(storage?.databaseSizeMb);
  const runs = $derived(metrics?.recentStats?.last7Days);

  let failed = $state(false);

  function fail(e: unknown, key: string) {
    failed = true;
    notify.fail(e, key);
  }

  function load() {
    failed = false;
    api
      .get<SystemInfo>('/api/system/info')
      .then((d) => (info = d))
      .catch((e) => fail(e, 'system-info'));
    api
      .get<AdminMetrics>('/api/admin/metrics')
      .then((d) => (metrics = d))
      .catch((e) => fail(e, 'metrics'));
  }

  $effect(load);

  $effect(() => {
    api
      .get<VersionInfo>('/api/admin/version')
      .then((d) => {
        version = d?.version ?? '';
        return fetch('https://api.github.com/repos/melosso/reef/releases/latest');
      })
      .then((r): Promise<GitHubRelease | null> | null => (r?.ok ? r.json() : null))
      .then((r) => {
        if (r?.tag_name) latest = { tag: r.tag_name, url: r.html_url ?? '' };
      })
      .catch(() => {});
  });

  const clean = (v: string) => v.replace(/^v/i, '').split(/[+-]/)[0];
  const outdated = $derived(
    !!latest &&
      !!version &&
      clean(latest.tag) !== clean(version) &&
      clean(latest.tag).localeCompare(clean(version), undefined, { numeric: true }) > 0,
  );

  function uptime(hours: number): string {
    if (hours < 1) return 'Less than an hour';
    const days = Math.floor(hours / 24);
    const rest = hours % 24;
    const h = `${rest} ${rest === 1 ? 'hour' : 'hours'}`;
    return days ? `${days} ${days === 1 ? 'day' : 'days'} ${h}` : h;
  }
</script>

{#if failed}<RetryLoad what="all system data" onretry={load} />{/if}
<section class="panel" aria-label="Server">
  <dl class="admin-facts">
    <div>
      <dt>Version</dt>
      <dd>{(info?.version ?? version).split('+')[0] || '—'}</dd>
    </div>
    <div>
      <dt>Environment</dt>
      <dd>{info?.environment ?? '—'}</dd>
    </div>
    <div>
      <dt>Uptime</dt>
      <dd>{info?.uptime?.hours !== undefined ? uptime(info.uptime.hours) : '—'}</dd>
    </div>
    <div>
      <dt>Reported at</dt>
      <dd>{formatDateTime(info?.timestamp) || '—'}</dd>
    </div>
  </dl>
  {#if latest}
    <p class="release">
      {#if outdated}
        <StatusMark kind="warn" label="Version {latest.tag} is available" />
        <a href={latest.url} target="_blank" rel="noopener noreferrer">Release notes</a>
      {:else if (info?.version ?? version).includes('-')}This is a prerelease build. Latest release {latest.tag}.
      {:else}<StatusMark kind="ok" label="Reef is up to date" />Latest release {latest.tag}{/if}
    </p>
  {/if}
</section>

{#if metrics}
  <div class="columns">
    <section class="panel">
      <h2 class="panel-head">Workflow activity</h2>
      <dl class="rows">
        <div>
          <dt>Active workflows</dt>
          <dd><a href="/workflows">{metrics.workflows?.active} of {metrics.workflows?.total}</a></dd>
        </div>
        <div>
          <dt>Running now</dt>
          <dd><a href="/executions?status=Running">{formatNumber(metrics.executions?.running)}</a></dd>
        </div>
        <div>
          <dt>Failed in the last 24 hours</dt>
          <dd>
            <a href="/executions?status=Failed&hours=24">
              <StatusMark kind={metrics.executions?.failedLast24h ? 'err' : 'ok'} label={formatNumber(metrics.executions?.failedLast24h)} />
            </a>
          </dd>
        </div>
      </dl>
      {#if runs}
        <div class="week">
          <h3>Last 7 days</h3>
          {#if runs.total}
            <div class="distribution" aria-hidden="true">
              <span style:width={`${(100 * (runs.success ?? 0)) / runs.total}%`}></span>
              <span style:width={`${(100 * (runs.failed ?? 0)) / runs.total}%`}></span>
            </div>
            <div class="legend">
              <StatusMark kind="ok" label="{formatNumber(runs.success)} succeeded" />
              <StatusMark kind="err" label="{formatNumber(runs.failed)} failed" />
              {#if runs.total > (runs.success ?? 0) + (runs.failed ?? 0)}
                <StatusMark kind="idle" label="{formatNumber(runs.total - (runs.success ?? 0) - (runs.failed ?? 0))} other" />
              {/if}
              {#if runs.avgDurationMs != null}<span class="muted">{formatDuration(runs.avgDurationMs)} average</span>{/if}
            </div>
          {:else}<p class="muted">No workflow runs in the last 7 days</p>{/if}
        </div>
      {/if}
    </section>
    <section class="panel">
      <h2 class="panel-head">Resources</h2>
      <dl class="rows">
        <div>
          <dt>Connections</dt>
          <dd><a href="/connections">{formatNumber(metrics.connections)}</a></dd>
        </div>
        <div>
          <dt>Users</dt>
          <dd><a href="/admin/users">{formatNumber(metrics.users)}</a></dd>
        </div>
        <div>
          <dt>API keys</dt>
          <dd><a href="/admin/api-keys">{formatNumber(metrics.apikeys)}</a></dd>
        </div>
        <div>
          <dt>Exports</dt>
          <dd>{formatNumber(storage?.exportsSizeMb)} MB</dd>
        </div>
        <div>
          <dt>Database</dt>
          <dd>{formatNumber(size)} MB</dd>
        </div>
      </dl>
      {#if threshold && size != null}
        <div class="storage">
          <progress aria-label="Database size relative to alert threshold" max={threshold} value={size} class={{ over: size >= threshold }}
          ></progress>
          <span class="muted">Alert threshold {formatNumber(threshold)} MB</span>
          {#if size >= threshold}<StatusMark kind="warn" label="Threshold reached" />{/if}
        </div>
      {/if}
    </section>
  </div>
{/if}

<style>
  dl,
  dd {
    margin: 0;
  }
  .columns {
    display: grid;
    gap: 16px;
  }
  dd {
    font-weight: 500;
    font-variant-numeric: tabular-nums;
    overflow-wrap: anywhere;
  }
  .release,
  .legend,
  .storage {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: 8px 16px;
  }
  .release {
    padding: 12px 18px;
    border-top: 1px solid var(--line);
  }
  .columns {
    grid-template-columns: 3fr 2fr;
  }
  .rows > div {
    display: flex;
    justify-content: space-between;
    align-items: center;
    padding: 10px 16px;
    border-bottom: 1px solid var(--line);
  }
  .rows a {
    text-underline-offset: 3px;
  }
  .week,
  .storage {
    padding: 16px;
  }
  .distribution,
  progress {
    width: 100%;
    height: 7px;
    accent-color: var(--accent);
  }
  progress.over {
    accent-color: var(--warn);
  }
  .distribution {
    display: flex;
    margin: 14px 0;
    background: var(--line-strong);
  }
  .distribution span {
    background: var(--ok);
  }
  .distribution span + span {
    background: var(--err);
  }
  @media (max-width: 1060px) {
    .columns {
      grid-template-columns: 1fr;
    }
  }
</style>
