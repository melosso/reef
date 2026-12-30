<script lang="ts">
  import { unsavedChanges } from '../../lib/unsavedChanges.svelte';
  import { openPreview } from '../../lib/preview';
  import type { NotificationPreview } from '../../models/NotificationPreview';
  import RetryLoad from '../RetryLoad.svelte';
  import CodeEditor from '../../editor/CodeEditor.svelte';
  import { api } from '../../lib/api';
  import type { NotificationTemplate } from '../../models/NotificationTemplate';
  import { confirm } from '../../lib/confirm.svelte';
  import { notify } from '../../lib/notify';
  import { tooltip } from '../../lib/tooltip';

  const TYPES: [string, string][] = [
    ['ProfileSuccess', 'Workflow succeeded'],
    ['ProfileFailure', 'Workflow failed'],
    ['JobSuccess', 'Job succeeded'],
    ['JobFailure', 'Job failed'],
    ['NewUser', 'User created'],
    ['NewApiKey', 'API key created'],
    ['NewWebhook', 'Webhook created'],
    ['NewEmailApproval', 'New email approval'],
    ['DatabaseSizeThreshold', 'Database size alert'],
  ];

  let type = $state(TYPES[0][0]);
  let t = $state<NotificationTemplate | null>(null);
  const changes = unsavedChanges(() => t);
  let failed = $state(false);
  let busy = $state<string | null>(null);

  async function load(kind: string) {
    t = null;
    failed = false;
    try {
      const template = await api.get<NotificationTemplate>(`/api/admin/notification-templates/${kind}`);
      if (kind !== type) return;
      t = template;
      changes.markSaved();
    } catch (e) {
      if (kind !== type) return;
      failed = true;
      notify.fail(e);
    }
  }

  $effect(() => {
    load(type);
  });

  async function selectType(select: HTMLSelectElement) {
    const next = select.value;
    select.value = type;
    if (await changes.canDiscard()) type = next;
  }

  function draft(template: NotificationTemplate): NotificationTemplate {
    return {
      templateType: type,
      subject: template.subject?.trim() ?? '',
      htmlBody: template.htmlBody?.trim() ?? '',
      ctaButtonText: template.ctaButtonText?.trim() || null,
      ctaUrlOverride: template.ctaUrlOverride?.trim() || null,
      isDefault: template.isDefault ?? false,
    };
  }

  async function preview() {
    if (!t) return;
    const body = draft(t);
    busy = 'preview';
    await openPreview(async () => {
      const result = await api.post<NotificationPreview>(`/api/admin/notification-templates/${type}/preview`, body);
      return { title: result.subject, content: result.htmlBody, format: 'HTML' };
    });
    busy = null;
  }

  async function save() {
    if (!t) return;
    const submitted = changes.snapshot();
    busy = 'save';
    try {
      await api.put(`/api/admin/notification-templates/${type}`, draft(t));
      changes.markSaved(submitted);
      notify.success('Email template saved', { key: 'etpl-save' });
    } catch (e) {
      notify.fail(e, 'etpl-save');
    } finally {
      busy = null;
    }
  }

  async function reset() {
    if (
      !(await confirm({
        title: 'Reset to the default template?',
        message: 'The subject, body and button text return to the built-in version.',
        confirm: 'Reset template',
        danger: true,
      }))
    )
      return;
    busy = 'reset';
    try {
      await api.post(`/api/admin/notification-templates/${type}/reset`);
      await load(type);
      notify.success('Template reset');
    } catch (e) {
      notify.fail(e);
    } finally {
      busy = null;
    }
  }
</script>

<div class="toolbar">
  <select id="e-type" aria-label="Notification" value={type} onchange={(e) => selectType(e.currentTarget)} disabled={!!busy}>
    {#each TYPES as [value, label] (value)}<option {value}>{label}</option>{/each}
  </select>
  <span class="spacer"></span>
  <button
    type="button"
    class="btn"
    disabled={!t || !!busy}
    aria-busy={busy === 'preview'}
    onclick={preview}
    {@attach tooltip(() => 'Preview in a new tab')}
  >
    Preview
  </button>
  <button type="button" class="btn danger" disabled={!t || !!busy} aria-busy={busy === 'reset'} onclick={reset}>Reset to default</button>
  <button type="button" class="btn primary" disabled={!t || !!busy} aria-busy={busy === 'save'} onclick={save}>Save template</button>
</div>

{#if t}
  <section class="panel">
    <h2 class="panel-head">Message</h2>
    <div class="panel-body fields">
      <div class="field">
        <label for="e-subject" {@attach tooltip(() => 'Supports placeholders in double braces')}>Subject</label>
        <input id="e-subject" bind:value={t.subject} />
      </div>
      <div class="grid2">
        <div class="field"><label for="e-cta">Button text</label><input id="e-cta" bind:value={t.ctaButtonText} /></div>
        <div class="field">
          <label for="e-ctaurl" {@attach tooltip(() => 'Overrides the Reef URL from the notification settings')}>Button URL</label>
          <input id="e-ctaurl" type="url" bind:value={t.ctaUrlOverride} />
        </div>
      </div>
    </div>
  </section>
  <section class="panel">
    <h2 class="panel-head"><label for="e-body">HTML body</label></h2>
    <div class="source">
      <CodeEditor id="e-body" label="HTML body" language="html" value={t.htmlBody ?? ''} rows={14} onchange={(v) => (t!.htmlBody = v)} />
    </div>
  </section>
{:else if failed}<RetryLoad what="email template" onretry={() => load(type)} />{/if}

<style>
  .panel-head label {
    margin: 0;
    font: inherit;
    color: inherit;
  }
  .source :global(.code) {
    width: 100%;
    height: clamp(320px, 100dvh - 420px, 640px);
    border: 0;
    border-radius: 0 0 var(--radius) var(--radius);
  }
</style>
