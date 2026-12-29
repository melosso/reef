<script lang="ts">
  import { unsavedChanges } from '../../lib/unsavedChanges.svelte';
  import { api } from '../../lib/api';
  import type { CheckResult } from '../../models/CheckResult';
  import type { Destination } from '../../models/Destination';
  import type { NotificationSettings } from '../../models/NotificationSettings';
  import { fieldErrors } from '../../lib/fieldErrors.svelte';
  import { notify } from '../../lib/notify';
  import { tooltip } from '../../lib/tooltip';

  type Toggle = { [K in keyof NotificationSettings]-?: NotificationSettings[K] extends boolean ? K : never }[keyof NotificationSettings];

  const EVENTS: [Toggle, string][] = [
    ['notifyOnProfileFailure', 'Workflow failed'],
    ['notifyOnProfileSuccess', 'Workflow succeeded'],
    ['notifyOnJobFailure', 'Job failed'],
    ['notifyOnJobSuccess', 'Job succeeded'],
    ['notifyOnNewApiKey', 'API key created'],
    ['notifyOnNewUser', 'User created'],
    ['notifyOnNewWebhook', 'Webhook created'],
  ];

  let s = $state<NotificationSettings | null>(null);
  let destinations = $state<Destination[]>([]);
  const available = $derived(destinations.filter((d) => d.isActive !== false));
  let thresholdMb = $state(1024);
  let busy = $state<string | null>(null);
  const problems = fieldErrors();

  let loading = $state(true);
  const changes = unsavedChanges(() => [s, thresholdMb]);

  async function load() {
    loading = true;
    try {
      const [settings, dests] = await Promise.all([
        api.get<Partial<NotificationSettings>>('/api/admin/notifications'),
        api.get<Destination[]>('/api/destinations?type=Email'),
      ]);
      destinations = (dests ?? []).filter((d) => d.type === 'Email');
      s = {
        isEnabled: false,
        destinationId: null,
        recipientEmails: '',
        notifyOnProfileFailure: true,
        notifyOnProfileSuccess: false,
        notifyOnImportProfileFailure: true,
        notifyOnImportProfileSuccess: false,
        notifyOnJobFailure: true,
        notifyOnJobSuccess: false,
        notifyOnDatabaseSizeThreshold: true,
        notifyOnNewApiKey: true,
        notifyOnNewUser: false,
        notifyOnNewWebhook: false,
        notifyOnNewEmailApproval: false,
        newEmailApprovalCooldownHours: 24,
        enableCTA: false,
        ctaUrl: '',
        ...(settings ?? {}),
      };
      thresholdMb = settings?.databaseSizeThresholdBytes ? Math.round(settings.databaseSizeThresholdBytes / 1048576) : 1024;
      changes.markSaved();
    } catch (e) {
      notify.fail(e, 'notif-load');
    } finally {
      loading = false;
    }
  }

  $effect(() => {
    load();
  });

  async function save(e: SubmitEvent) {
    e.preventDefault();
    if (!s) return;
    const submitted = changes.snapshot();
    problems.clear();
    busy = 'save';
    try {
      const dest = destinations.find((d) => d.id === s!.destinationId);
      await api.post('/api/admin/notifications', {
        ...s,
        id: s.id ?? null,
        destinationId: s.destinationId || null,
        destinationName: dest?.name ?? null,
        recipientEmails: s.recipientEmails?.trim() || null,
        ctaUrl: s.ctaUrl?.trim() || null,
        databaseSizeThresholdBytes: Number(thresholdMb) * 1048576,
        newEmailApprovalCooldownHours: Number(s.newEmailApprovalCooldownHours),
        createdAt: s.createdAt ?? new Date().toISOString(),
        updatedAt: new Date().toISOString(),
      });
      changes.markSaved(submitted);
      notify.success('Notification settings saved', { key: 'notif-save' });
    } catch (err) {
      problems.read(err);
      notify.fail(err, 'notif-save');
    } finally {
      busy = null;
    }
  }

  async function test() {
    if (!s) return;
    busy = 'test';
    try {
      const r = await api.post<CheckResult>('/api/admin/notifications/test', {
        destinationId: s.destinationId || null,
        recipientEmails: s.recipientEmails?.trim() || null,
      });
      if (r?.success === false) throw new Error(r.message || 'Test email failed.');
      notify.success(r?.message || 'Test email sent', { key: 'notif-test' });
    } catch (err) {
      notify.fail(err, 'notif-test');
    } finally {
      busy = null;
    }
  }
</script>

{#if s}
  <form class="fields" onsubmit={save}>
    <div class="toolbar">
      <label class="check"><input type="checkbox" role="switch" bind:checked={s.isEnabled} />Send email notifications</label>
      <span class="spacer"></span>
      {#if available.length}
        <button type="button" class="btn" disabled={!!busy} aria-busy={busy === 'test'} onclick={test}>Send test email</button>
      {/if}
      <button type="submit" class="btn primary" disabled={!!busy} aria-busy={busy === 'save'}>Save settings</button>
    </div>

    <div class="settings-grid">
      <div class="fields">
        <section class="panel">
          <h2 class="panel-head">Delivery</h2>
          <div class="panel-body fields">
            <div class="field">
              {#if available.length}
                <label for="n-dest">Email destination</label>
                <select id="n-dest" bind:value={s.destinationId} aria-invalid={problems.invalid('DestinationId')}>
                  <option value={null}>Choose</option>
                  {#each available as d (d.id)}<option value={d.id}>{d.name}</option>{/each}
                </select>
              {:else}
                <div class="setup-label">Email destination</div>
                <div class="setup">
                  {#if destinations.length}
                    <a class="btn" href="/destinations">Manage destinations</a>
                    <span class="muted">Turn on an email destination first.</span>
                  {:else}
                    <a class="btn" href="/destinations/new?from=notifications">Set up email</a>
                    <span class="muted">Connect an email provider first.</span>
                  {/if}
                </div>
              {/if}
            </div>
            <div class="field">
              <label for="n-to" {@attach tooltip(() => 'Comma-separated email addresses')}>Recipients</label>
              <input id="n-to" bind:value={s.recipientEmails} placeholder="ops@example.com" />
            </div>
            <label class="check">Add a link button to Reef<input type="checkbox" role="switch" bind:checked={s.enableCTA} /></label>
            {#if s.enableCTA}
              <div class="field">
                <label for="n-cta">Reef URL</label>
                <input id="n-cta" type="url" placeholder="https://reef.example.com" bind:value={s.ctaUrl} />
              </div>
            {/if}
          </div>
        </section>

        <section class="panel">
          <h2 class="panel-head">Alerts</h2>
          <div class="rule">
            <label class="check">
              Database size above threshold<input type="checkbox" role="switch" bind:checked={s.notifyOnDatabaseSizeThreshold} />
            </label>
            {#if s.notifyOnDatabaseSizeThreshold}
              <div class="limit">
                <label for="n-db">Threshold in MB</label><input
                  id="n-db"
                  type="number"
                  bind:value={thresholdMb}
                  aria-invalid={problems.invalid('DatabaseSizeThresholdBytes')}
                />
              </div>
            {/if}
          </div>
          <div class="rule">
            <label class="check">
              New pending email approvals<input type="checkbox" role="switch" bind:checked={s.notifyOnNewEmailApproval} />
            </label>
            {#if s.notifyOnNewEmailApproval}
              <div class="limit">
                <label for="n-cool" {@attach tooltip(() => 'Minimum time between two approval alerts')}>Cooldown in hours</label>
                <input id="n-cool" type="number" bind:value={s.newEmailApprovalCooldownHours} />
              </div>
            {/if}
          </div>
        </section>
      </div>

      <section class="panel">
        <h2 class="panel-head">Events</h2>
        {#each EVENTS as [key, label] (key)}
          <label class="check rule">{label}<input type="checkbox" role="switch" bind:checked={s[key]} /></label>
        {/each}
      </section>
    </div>
  </form>
{:else if loading}
  <p class="muted">Loading notification settings</p>
{:else}
  <div><button type="button" class="btn" onclick={load}>Retry loading settings</button></div>
{/if}

<style>
  .setup-label {
    color: var(--soft);
    font-size: 13px;
    font-weight: 500;
    margin-bottom: 6px;
  }
  .setup {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 8px;
  }
  .panel .check,
  .limit {
    display: flex;
    align-items: center;
    justify-content: space-between;
  }
  .rule {
    padding: 10px 16px;
  }
  .rule + .rule {
    border-top: 1px solid var(--line);
  }
  .limit {
    margin-top: 8px;
  }
  .limit label {
    margin: 0;
    font-weight: 400;
  }
  .limit input {
    width: 116px;
  }
</style>
