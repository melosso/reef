<script lang="ts">
  import RetryLoad from '../components/RetryLoad.svelte';
  import { unsavedChanges } from '../lib/unsavedChanges.svelte';
  import { peek } from '../lib/responseCache';
  import { CircleCheck, Copy, History, Pencil, Play, Plus, RotateCcw, Trash2, TriangleAlert, X } from '@lucide/svelte';
  import StrokeBackground from '../components/StrokeBackground.svelte';
  import Page from '../components/Page.svelte';
  import Sheet from '../components/Sheet.svelte';
  import SortButton from '../components/SortButton.svelte';
  import { sorting } from '../lib/sorting.svelte';
  import StatusMark from '../components/StatusMark.svelte';
  import type { StatusKind } from '../components/StatusMark.svelte';
  import { api, ApiError, type FieldError } from '../lib/api';
  import { confirm } from '../lib/confirm.svelte';
  import { formatDateTime, formatNumber, formatRelative } from '../lib/format';
  import { copyText, notify } from '../lib/notify';
  import { navigate } from '../lib/router.svelte';
  import { detailRoute } from '../lib/detailRoute.svelte';
  import { tooltip } from '../lib/tooltip';
  import type { Job } from '../models/Job';
  import type { JobExecution } from '../models/JobExecution';
  import type { JobOutcome } from '../models/JobOutcome';
  import { jobOutcome } from '../lib/jobOutcome';
  import type { PagedResult } from '../models/PagedResult';
  import type { QueueMetrics } from '../models/QueueMetrics';
  import type { Webhook } from '../models/Webhook';

  const STATUS: Record<string, [string, StatusKind]> = {
    0: ['Idle', 'idle'],
    1: ['Queued', 'run'],
    2: ['Running', 'run'],
    3: ['Completed', 'ok'],
    4: ['Failed', 'err'],
    5: ['Cancelled', 'off'],
    6: ['Disabled', 'off'],
    7: ['Waiting', 'warn'],
    8: ['Retrying', 'run'],
  };
  const STATUS_NAMES: Record<string, number> = {
    Idle: 0,
    Scheduled: 1,
    Queued: 1,
    Running: 2,
    Completed: 3,
    Failed: 4,
    Cancelled: 5,
    Disabled: 6,
    Waiting: 7,
    Retrying: 8,
  };
  const SCHEDULES = ['Manual', 'Cron', 'Interval', 'Daily', 'Weekly', 'Monthly'];
  const SCHEDULE_NAMES: Record<string, number> = {
    Manual: 0,
    Cron: 1,
    CronExpression: 1,
    Interval: 2,
    Daily: 3,
    Weekly: 4,
    Monthly: 5,
    OnDependency: 6,
    Webhook: 7,
    FileWatcher: 8,
  };
  const PRIORITIES = ['Low', 'Normal', 'High', 'Critical'];
  const PRIORITY_NAMES: Record<string, number> = { Low: 0, Normal: 1, High: 2, Critical: 3 };
  const DAYS = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'];
  const FILTERS_KEY = 'reef_jobs_filters_v3';
  const TASKS: Record<string, string> = {
    Cleanup: 'Clean up old files and runs',
    HealthCheck: 'Health check',
    BackupDatabase: 'Back up the database',
  };

  interface Form {
    id?: string;
    name: string;
    description: string;
    type: string;
    scheduleType: number;
    cronExpression: string;
    intervalMinutes: number;
    startTime: string;
    weekDays: number[];
    monthDay: number;
    priority: number;
    maxRetries: number;
    timeoutMinutes: number;
    allowConcurrent: boolean;
    tags: string;
    isEnabled: boolean;
    autoPauseEnabled: boolean;
  }

  const num = (v: string | number | null | undefined, map: Record<string, number>) =>
    (typeof v === 'string' ? (map[v] ?? Number.parseInt(v, 10)) : v) ?? 0;

  function stored() {
    const empty = { search: '', health: '', status: '' };
    try {
      return { ...empty, ...JSON.parse(localStorage.getItem(FILTERS_KEY) ?? '{}') };
    } catch {
      return empty;
    }
  }

  const seed = peek<Job[] | PagedResult<Job>>('/api/jobs');
  let jobs = $state<Job[]>(Array.isArray(seed) ? seed : (seed?.data ?? []));
  let metrics = $state<QueueMetrics | null>(peek('/api/jobs/queue/metrics') ?? null);
  let loaded = $state(seed !== undefined);
  let failed = $state(false);
  let filters = $state(stored());
  let form = $state<Form | null>(null);
  const changes = unsavedChanges(() => form);
  let errors = $state<FieldError[]>([]);
  let tab = $state<'settings' | 'webhooks'>('settings');
  let hooks = $state<Webhook[]>([]);
  let revealed = $state('');
  let busy = $state<string | null>(null);

  $effect(() => {
    try {
      localStorage.setItem(FILTERS_KEY, JSON.stringify(filters));
    } catch {}
  });

  async function load() {
    try {
      const j = await api.get<Job[] | PagedResult<Job>>('/api/jobs');
      jobs = Array.isArray(j) ? j : (j?.data ?? []);
      loaded = true;
      failed = false;
    } catch (e) {
      failed = !loaded;
      notify.fail(e, 'jobs');
      return;
    }
    const paused = jobs.filter(isPaused).length;
    if (paused)
      notify.warning(`${paused} ${paused === 1 ? 'job is' : 'jobs are'} auto-paused after repeated failures.`, { key: 'jobs-paused' });
  }

  async function loadMetrics() {
    metrics = await api.get<QueueMetrics>('/api/jobs/queue/metrics').catch(() => null);
  }

  $effect(() => {
    load();
    loadMetrics();
    const timer = setInterval(loadMetrics, 15000);
    return () => clearInterval(timer);
  });

  const records = detailRoute('/jobs', { create, edit, dismiss });

  const isPaused = (j: Job) => (j.tags ?? '').includes('circuit-breaker');

  function health(j: Job): { label: string; kind: StatusKind; hint: string } {
    const f = j.consecutiveFailures || 0;
    if (isPaused(j)) return { label: 'Auto-paused', kind: 'err', hint: 'Paused after 10 consecutive failures' };
    if (f >= 7) return { label: 'Failing', kind: 'err', hint: `${f} consecutive failures. Auto-pause follows at 10.` };
    if (f >= 3) return { label: 'Warning', kind: 'warn', hint: `${f} consecutive failures` };
    if (!j.isEnabled) return { label: 'Off', kind: 'off', hint: 'Turned off' };
    return { label: 'Healthy', kind: 'ok', hint: 'No recent failures' };
  }

  const taskOf = (j: Job) => TASKS[String(j.type)] ?? String(j.type);

  function schedule(j: Job): string {
    const t = num(j.scheduleType, SCHEDULE_NAMES);
    if (t === 1) return `Cron ${j.cronExpression ?? ''}`;
    if (t === 2) return `Every ${j.intervalMinutes} min`;
    if (t === 3) return `Daily at ${String(j.startTime ?? '').slice(0, 5)}`;
    if (t === 4) return `Weekly at ${String(j.startTime ?? '').slice(0, 5)}`;
    if (t === 5) return `Monthly on day ${j.monthDay ?? 1}`;
    if (t === 6) return 'On dependency';
    if (t === 7) return 'Webhook';
    if (t === 8) return 'File watcher';
    return 'Manual';
  }

  const visible = $derived(
    jobs.filter((j) => {
      const f = j.consecutiveFailures || 0;
      const paused = isPaused(j);
      const h = filters.health;
      if (h === 'auto-paused' && !paused) return false;
      if (h === 'failing' && (f < 7 || paused)) return false;
      if (h === 'warning' && (f < 3 || f >= 7 || paused)) return false;
      if (h === 'healthy' && (f >= 3 || paused || !j.isEnabled)) return false;
      if (h === 'disabled' && j.isEnabled) return false;
      if (filters.status !== '' && num(j.status, STATUS_NAMES) !== Number(filters.status)) return false;
      const term = filters.search.trim().toLowerCase();
      return (
        !term ||
        [j.name, taskOf(j)].some((v) =>
          String(v ?? '')
            .toLowerCase()
            .includes(term),
        )
      );
    }),
  );

  function blank(): Form {
    return {
      name: '',
      description: '',
      type: 'Cleanup',
      scheduleType: 0,
      cronExpression: '',
      intervalMinutes: 60,
      startTime: '02:00',
      weekDays: [],
      monthDay: 1,
      priority: 1,
      maxRetries: 3,
      timeoutMinutes: 60,
      allowConcurrent: false,
      tags: '',
      isEnabled: true,
      autoPauseEnabled: true,
    };
  }

  function create() {
    form = blank();
    changes.markSaved();
    tab = 'settings';
  }

  async function edit(id: string) {
    try {
      const j = await api.get<Job>(`/api/jobs/${id}`);
      form = {
        id: j.id,
        name: j.name,
        description: j.description ?? '',
        type: String(j.type ?? 'Cleanup'),
        scheduleType: num(j.scheduleType, SCHEDULE_NAMES),
        cronExpression: j.cronExpression ?? '',
        intervalMinutes: j.intervalMinutes ?? 60,
        startTime: String(j.startTime ?? '02:00').slice(0, 5),
        weekDays: String(j.weekDays ?? '')
          .split(',')
          .filter(Boolean)
          .map(Number),
        monthDay: j.monthDay ?? 1,
        priority: num(j.priority, PRIORITY_NAMES),
        maxRetries: j.maxRetries ?? 3,
        timeoutMinutes: j.timeoutMinutes ?? 60,
        allowConcurrent: !!j.allowConcurrent,
        tags: j.tags ?? '',
        isEnabled: j.isEnabled !== false,
        autoPauseEnabled: j.autoPauseEnabled !== false,
      };
      changes.markSaved();
      tab = 'settings';
      revealed = '';
      hooks = await api.get<Webhook[]>(`/api/webhooks?jobId=${id}`).catch(() => []);
    } catch (e) {
      notify.fail(e);
    }
  }

  function dismiss() {
    form = null;
    errors = [];
  }

  function close() {
    records.close();
  }

  async function save(e: SubmitEvent) {
    e.preventDefault();
    if (!form) return;
    busy = 'save';
    const t = form.scheduleType;
    const body = {
      ...(form.id ? { id: form.id } : {}),
      name: form.name,
      description: form.description,
      type: form.type,
      scheduleType: t,
      cronExpression: t === 1 ? form.cronExpression || null : null,
      intervalMinutes: t === 2 ? Number(form.intervalMinutes) || null : null,
      startTime: t >= 3 ? form.startTime || null : null,
      weekDays: t === 4 ? [...form.weekDays].sort().join(',') || null : null,
      monthDay: t === 5 ? Number(form.monthDay) || null : null,
      priority: Number(form.priority),
      maxRetries: Number(form.maxRetries),
      timeoutMinutes: Number(form.timeoutMinutes),
      allowConcurrent: form.allowConcurrent,
      tags: form.tags,
      isEnabled: form.isEnabled,
      autoPauseEnabled: form.autoPauseEnabled,
    };
    try {
      if (form.id) await api.put(`/api/jobs/${form.id}`, body);
      else await api.post('/api/jobs', body);
      notify.success(`${form.name} saved`, { key: 'job-save' });
      changes.markSaved();
      close();
      await load();
    } catch (err) {
      errors = err instanceof ApiError ? err.errors : [];
      notify.fail(err, 'job-save');
    } finally {
      busy = null;
    }
  }

  const OUTCOME_LABEL: Record<Exclude<JobOutcome, 'running'>, string> = {
    success: 'Completed',
    partial: 'Completed with errors',
    failed: 'Failed',
  };
  let outcomes = $state<Record<string, Exclude<JobOutcome, 'running'>>>({});

  const latestExecution = (id: string) =>
    api
      .get<JobExecution[]>(`/api/jobs/${id}/executions?limit=1`)
      .then((found) => found[0] ?? null)
      .catch(() => null);

  async function trigger(j: Job) {
    const key = `job-run-${j.id}`;
    busy = `run-${j.id}`;
    try {
      const before = (await latestExecution(j.id))?.id ?? '';
      await api.post(`/api/jobs/${j.id}/trigger`);
      let execution: JobExecution | null = null;
      let outcome: JobOutcome = 'running';
      for (let i = 0; i < 120 && outcome === 'running'; i++) {
        await new Promise((r) => setTimeout(r, 1000));
        execution = await latestExecution(j.id);
        if (execution && execution.id > before) outcome = jobOutcome(execution);
      }
      if (outcome === 'running') notify.info(`${j.name} is still running`, { key });
      else {
        if (outcome === 'success') notify.success(`${j.name} completed`, { key });
        else if (outcome === 'partial')
          notify.warning(`${j.name} completed with errors`, {
            key,
            description: execution?.errorMessage ?? 'Open the execution for details.',
          });
        else notify.error(`${j.name} failed`, { key, description: execution?.errorMessage ?? undefined });
        outcomes[j.id] = outcome;
        setTimeout(() => delete outcomes[j.id], 4000);
      }
      await Promise.all([load(), loadMetrics()]);
    } catch (e) {
      notify.fail(e, key);
    } finally {
      busy = null;
    }
  }

  async function act(j: Job, path: string, message: string) {
    try {
      await api.post(`/api/jobs/${j.id}/${path}`);
      notify.success(message);
      await load();
    } catch (e) {
      notify.fail(e);
    }
  }

  async function remove(j: Job) {
    if (
      !(await confirm({
        title: `Delete ${j.name}?`,
        message: 'Deleted jobs cannot be restored. The execution history stays.',
        confirm: 'Delete job',
        danger: true,
      }))
    )
      return;
    try {
      await api.del(`/api/jobs/${j.id}`);
      notify.success(`${j.name} deleted`);
      if (form?.id === j.id) {
        changes.markSaved();
        close();
      }
      await load();
    } catch (e) {
      notify.fail(e);
    }
  }

  async function hookAction(action: 'add' | 'toggle' | 'regenerate' | 'delete', hook?: Webhook) {
    if (!form?.id || (action !== 'add' && !hook)) return;
    try {
      if (action === 'add') reveal((await api.post<Webhook>('/api/webhooks', { jobId: form.id })).url ?? '');
      if (action === 'toggle') await api.post(`/api/webhooks/${hook!.id}/${hook!.isActive ? 'disable' : 'enable'}`);
      if (action === 'regenerate') {
        if (
          !(await confirm({
            title: 'Create a new token?',
            message: 'The current webhook URL stops working.',
            confirm: 'Create new token',
            danger: true,
          }))
        )
          return;
        reveal((await api.post<Webhook>(`/api/webhooks/${hook!.id}/regenerate`)).url ?? '');
      }
      if (action === 'delete') {
        if (
          !(await confirm({
            title: 'Delete webhook?',
            message: 'Calls to this webhook URL fail after deletion.',
            confirm: 'Delete webhook',
            danger: true,
          }))
        )
          return;
        await api.del(`/api/webhooks/${hook!.id}`);
      }
      hooks = await api.get<Webhook[]>(`/api/webhooks?jobId=${form.id}`);
    } catch (e) {
      notify.fail(e);
    }
  }

  function reveal(url: string) {
    revealed = url;
    copyText(url);
  }
  const sort = sorting('jobs');
  const sorted = $derived(
    sort.apply(visible, {
      name: (r) => r.name,
      schedule,
      status: (r) => STATUS[num(r.status, STATUS_NAMES)]?.[0],
      health: (r) => health(r).label,
      runs: (r) => r.lastRunTime,
    }),
  );
</script>

<Page crumbs={[{ label: 'Jobs' }]} wide>
  {#snippet actions()}
    <button type="button" class="btn primary" onclick={() => records.open('new')}><Plus size={15} />New job</button>
  {/snippet}
  <div class="page-body admin">
    {#if metrics}
      <dl class="panel admin-facts" aria-label="Job queue">
        <div>
          <dt>Active jobs</dt>
          <dd>{formatNumber(metrics.activeJobs)} of {formatNumber(metrics.maxConcurrentJobs)}</dd>
        </div>
        <div>
          <dt>Waiting</dt>
          <dd>{formatNumber(metrics.queueDepth)}</dd>
        </div>
        <div>
          <dt>Free slots</dt>
          <dd>{formatNumber(metrics.availableSlots)}</dd>
        </div>
        <div>
          <dt>Processed</dt>
          <dd>{formatNumber(metrics.totalDequeued)}</dd>
        </div>
      </dl>
    {/if}

    <div class="toolbar" hidden={loaded && jobs.length === 0}>
      <input type="search" placeholder="Search job or task" aria-label="Search jobs" bind:value={filters.search} />
      <select aria-label="Health" bind:value={filters.health}>
        <option value="">All health</option><option value="auto-paused">Auto-paused</option><option value="failing">Failing</option>
        <option value="warning">Warning</option><option value="healthy">Healthy</option><option value="disabled">Off</option>
      </select>
      <select aria-label="Status" bind:value={filters.status}>
        <option value="">All statuses</option>
        {#each Object.entries(STATUS) as [value, [label]] (value)}<option {value}>{label}</option>{/each}
      </select>
      {#if Object.values(filters).some(Boolean)}<button
          type="button"
          class="link"
          onclick={() => (filters = { search: '', health: '', status: '' })}
        >
          Clear filters
        </button>{/if}
    </div>

    <div class="table-wrap">
      <table class="data">
        <thead>
          <tr>
            <th aria-sort={sort.aria('name')}><SortButton {sort} key="name" label="Job" /></th><th
              class="schedule"
              aria-sort={sort.aria('schedule')}
            >
              <SortButton {sort} key="schedule" label="Schedule" />
            </th><th aria-sort={sort.aria('status')}><SortButton {sort} key="status" label="Status" /></th><th
              aria-sort={sort.aria('health')}
            >
              <SortButton {sort} key="health" label="Health" />
            </th><th aria-sort={sort.aria('runs')}><SortButton {sort} key="runs" label="Runs" /></th><th>
              <span class="sr">Actions</span>
            </th>
          </tr>
        </thead>
        <tbody>
          {#each sorted as j (j.id)}
            {const h = $derived(health(j))}
            {const s = $derived(STATUS[num(j.status, STATUS_NAMES)] ?? ['Unknown', 'idle'])}
            <tr
              class={['clickable', { failed: s[1] === 'err' || h.kind === 'err' }]}
              onclick={(e) => {
                if (!(e.target as Element).closest('button, a')) records.open(j.id);
              }}
            >
              <td>
                <span class="strong" {@attach tooltip(() => j.description)}>{j.name}</span>
                {#if taskOf(j) !== j.name}<span class="muted small">{taskOf(j)}</span>{/if}
                <span class="compact muted small">{schedule(j)}</span>
              </td>
              <td class="schedule">{schedule(j)}</td>
              <td><StatusMark kind={s[1]} label={s[0]} /></td>
              <td><span {@attach tooltip(() => h.hint)}><StatusMark kind={h.kind} label={h.label} /></span></td>
              <td class="times">
                <div {@attach tooltip(() => formatDateTime(j.lastRunTime))}>
                  <span class="muted">Last</span>
                  {j.lastRunTime ? formatRelative(j.lastRunTime) : 'Never'}
                </div>
                <div {@attach tooltip(() => formatDateTime(j.nextRunTime))}>
                  <span class="muted">Next</span>
                  {j.nextRunTime ? formatRelative(j.nextRunTime) : '—'}
                </div>
              </td>
              <td class="actions">
                <div class="job-actions">
                  <button
                    type="button"
                    class={[
                      'btn ghost icon run',
                      { ok: outcomes[j.id] === 'success', warn: outcomes[j.id] === 'partial', err: outcomes[j.id] === 'failed' },
                    ]}
                    aria-label={outcomes[j.id] ? `${j.name}: ${OUTCOME_LABEL[outcomes[j.id]]}` : `Run ${j.name}`}
                    aria-busy={busy === `run-${j.id}`}
                    {@attach tooltip(() => (outcomes[j.id] ? OUTCOME_LABEL[outcomes[j.id]] : 'Run now'))}
                    onclick={() => trigger(j)}
                  >
                    {#if outcomes[j.id] === 'success'}<CircleCheck size={15} />{:else if outcomes[j.id] === 'partial'}<TriangleAlert
                        size={15}
                      />{:else if outcomes[j.id] === 'failed'}<X size={15} />{:else}<Play size={15} />{/if}
                  </button>
                  {#if isPaused(j)}<button
                      type="button"
                      class="btn ghost icon"
                      aria-label="Resume {j.name}"
                      {@attach tooltip(() => 'Resume')}
                      onclick={() => act(j, 'resume', `${j.name} resumed`)}
                    >
                      <RotateCcw size={15} />
                    </button>{/if}
                  {#if (j.consecutiveFailures || 0) > 0}<button
                      type="button"
                      class="btn ghost icon"
                      aria-label="Acknowledge failures of {j.name}"
                      {@attach tooltip(() => 'Acknowledge failures')}
                      onclick={() => act(j, 'acknowledge-failures', 'Failures acknowledged')}
                    >
                      <CircleCheck size={15} />
                    </button>{/if}
                  <button
                    type="button"
                    class="btn ghost icon"
                    aria-label="History of {j.name}"
                    {@attach tooltip(() => 'Execution history')}
                    onclick={() => navigate(`/executions?job=${j.id}`)}
                  >
                    <History size={15} />
                  </button>
                  <button
                    type="button"
                    class="btn ghost icon"
                    aria-label="Edit {j.name}"
                    {@attach tooltip(() => 'Edit')}
                    onclick={() => records.open(j.id)}
                  >
                    <Pencil size={15} />
                  </button>
                  <button
                    type="button"
                    class="btn ghost icon danger"
                    aria-label="Delete {j.name}"
                    {@attach tooltip(() => 'Delete')}
                    onclick={() => remove(j)}
                  >
                    <Trash2 size={15} />
                  </button>
                </div>
              </td>
            </tr>
          {:else}
            <tr>
              <td colspan="6" class="empty">
                {#if failed}<RetryLoad what="jobs" onretry={load} />
                {:else if !loaded}Loading jobs
                {:else if jobs.length === 0}
                  <div class="empty-state">
                    <StrokeBackground subtle />
                    <h2>No jobs</h2>
                    <p>A job runs a maintenance task on a schedule: cleanup, health check or database backup.</p>
                    <button type="button" class="btn primary" onclick={() => records.open('new')}>New job</button>
                  </div>
                {:else}No job matches the filters.{/if}
              </td>
            </tr>
          {/each}
        </tbody>
      </table>
    </div>
  </div>
</Page>

{#if form}
  <Sheet title={form.id ? form.name || 'Job' : 'New job'} onclose={close}>
    {#if form.id}
      <div class="tabs" role="tablist">
        <button type="button" role="tab" aria-selected={tab === 'settings'} onclick={() => (tab = 'settings')}>Settings</button>
        <button type="button" role="tab" aria-selected={tab === 'webhooks'} onclick={() => (tab = 'webhooks')}>
          Webhooks <span class="num muted">{hooks.length}</span>
        </button>
      </div>
    {/if}
    {#if tab === 'settings'}
      <form id="job-form" class="fields" onsubmit={save}>
        <div class="field">
          <label for="j-name">Name</label><input
            id="j-name"
            bind:value={form.name}
            autocomplete="off"
            aria-invalid={errors.some((x) => x.field === 'Name') ? 'true' : undefined}
          />
        </div>
        <div class="field">
          <label for="j-desc">Description</label><textarea id="j-desc" rows="2" bind:value={form.description}></textarea>
        </div>
        <div class="field">
          <label for="j-task">Task</label>
          <select id="j-task" bind:value={form.type}>
            {#each Object.entries(TASKS) as [value, label] (value)}<option {value}>{label}</option>{/each}
          </select>
        </div>
        <div class="field">
          <label for="j-sched">Schedule</label>
          <select id="j-sched" bind:value={form.scheduleType}>
            {#each SCHEDULES as label, i (i)}<option value={i}>{label}</option>{/each}
          </select>
        </div>
        {#if form.scheduleType === 1}
          <div class="field">
            <label for="j-cron" {@attach tooltip(() => '0 2 * * * runs daily at 02:00')}>Cron expression</label><input
              id="j-cron"
              class="number"
              placeholder="0 2 * * *"
              bind:value={form.cronExpression}
            />
          </div>
        {:else if form.scheduleType === 2}
          <div class="field">
            <label for="j-int">Interval in minutes</label><input id="j-int" type="number" bind:value={form.intervalMinutes} />
          </div>
        {:else if form.scheduleType >= 3}
          {#if form.scheduleType === 4}
            <fieldset class="days">
              <legend>Days</legend>{#each DAYS as day, i (day)}<label class="check">
                  <input
                    type="checkbox"
                    role="switch"
                    checked={form.weekDays.includes(i)}
                    onchange={(e) => {
                      form!.weekDays = e.currentTarget.checked ? [...form!.weekDays, i] : form!.weekDays.filter((d) => d !== i);
                    }}
                  />{day}
                </label>{/each}
            </fieldset>
          {/if}
          {#if form.scheduleType === 5}
            <div class="field">
              <label for="j-mday">Day of the month</label><input id="j-mday" type="number" bind:value={form.monthDay} />
            </div>
          {/if}
          <div class="field">
            <label for="j-time" {@attach tooltip(() => 'Server time')}>Start time</label><input
              id="j-time"
              type="time"
              class="number"
              bind:value={form.startTime}
            />
          </div>
        {/if}
        <div class="grid2">
          <div class="field">
            <label for="j-prio">Priority</label><select id="j-prio" bind:value={form.priority}>
              {#each PRIORITIES as label, i (i)}<option value={i}>{label}</option>{/each}
            </select>
          </div>
          <div class="field">
            <label for="j-retry">Retries</label><input id="j-retry" type="number" bind:value={form.maxRetries} />
          </div>
        </div>
        <div class="field">
          <label for="j-timeout">Timeout in minutes</label><input id="j-timeout" type="number" bind:value={form.timeoutMinutes} />
        </div>
        <div class="field">
          <label for="j-tags">Tags</label><input id="j-tags" bind:value={form.tags} {@attach tooltip(() => 'Comma-separated')} />
        </div>
        <label class="check"><input type="checkbox" role="switch" bind:checked={form.allowConcurrent} />Allow concurrent runs</label>
        <label class="check"><input type="checkbox" role="switch" bind:checked={form.isEnabled} />Enable job</label>
        <label class="check" {@attach tooltip(() => 'Pause the job after 10 consecutive failures')}>
          <input type="checkbox" role="switch" bind:checked={form.autoPauseEnabled} />Auto-pause on repeated failures
        </label>
      </form>
    {:else}
      <div class="fields">
        <p class="muted">A webhook runs this job on an HTTP POST to its URL.</p>
        {#each hooks as hook (hook.id)}
          <div class="hook">
            <span class="token">{hook.token}</span>
            <span class="muted">{hook.isActive ? 'On' : 'Off'}, <span class="num">{hook.triggerCount ?? 0}</span> calls</span>
            <span class="links">
              <button type="button" class="link" onclick={() => copyText(`curl -X POST ${location.origin}/webhooks/${hook.token}`)}>
                <Copy size={12} /> curl
              </button>
              <button type="button" class="link" onclick={() => hookAction('toggle', hook)}>
                {hook.isActive ? 'Disable' : 'Enable'}
              </button>
              <button type="button" class="link" onclick={() => hookAction('regenerate', hook)}>New token</button>
              <button type="button" class="link danger" onclick={() => hookAction('delete', hook)}>Delete</button>
            </span>
          </div>
        {:else}
          <p class="muted">No webhooks</p>
        {/each}
        <div><button type="button" class="btn" onclick={() => hookAction('add')}><Plus size={14} />Add webhook</button></div>
        {#if revealed}
          <div class="field">
            <label for="j-hook">Webhook URL. The token is displayed once.</label><input
              id="j-hook"
              readonly
              value={revealed}
              onfocus={(e) => e.currentTarget.select()}
            />
          </div>
        {/if}
      </div>
    {/if}
    {#snippet footer()}
      {#if tab === 'settings'}
        <button type="button" class="btn" onclick={close}>Cancel</button>
        <button type="submit" form="job-form" class="btn primary" aria-busy={busy === 'save'}>Save</button>
      {:else}
        <button type="button" class="btn" onclick={close}>Close</button>
      {/if}
    {/snippet}
  </Sheet>
{/if}

<style>
  .run.ok {
    color: var(--ok);
  }
  .run.warn {
    color: var(--warn);
  }
  .run.err {
    color: var(--err);
  }
  .strong {
    font-weight: 500;
    display: block;
  }
  .small {
    font-size: 12px;
  }
  .compact {
    display: none;
  }
  .times span {
    display: inline-block;
    width: 34px;
  }
  .job-actions {
    display: flex;
    justify-content: flex-end;
    gap: 4px;
  }
  @media (max-width: 1150px) {
    .schedule {
      display: none;
    }
    .compact {
      display: block;
    }
    .times {
      min-width: 132px;
    }
    .job-actions {
      flex-wrap: wrap;
      width: 52px;
    }
  }
  .days {
    border: 1px solid var(--line);
    border-radius: var(--radius);
    padding: 10px 12px;
    margin: 0;
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 8px;
  }
  .days legend {
    font-size: 13px;
    font-weight: 500;
    color: var(--soft);
    padding: 0 4px;
  }
  .hook {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 6px 12px;
    padding: 8px 0;
    border-bottom: 1px solid var(--line);
  }
  .token {
    flex: 1;
    min-width: 0;
    overflow: hidden;
    text-overflow: ellipsis;
  }
  .links {
    display: flex;
    gap: 10px;
  }
  .links button {
    display: inline-flex;
    align-items: center;
    gap: 3px;
  }
  .danger {
    color: var(--err);
  }
</style>
