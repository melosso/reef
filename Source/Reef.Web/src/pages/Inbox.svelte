<script lang="ts">
  import { Check, Paperclip, X } from '@lucide/svelte';
  import { tick } from 'svelte';
  import { SvelteSet } from 'svelte/reactivity';
  import ApprovalPreview from '../components/ApprovalPreview.svelte';
  import StepPreview from '../components/StepPreview.svelte';
  import StatusMark from '../components/StatusMark.svelte';
  import { api } from '../lib/api';
  import { formatDateTime, formatRelative } from '../lib/format';
  import { notify } from '../lib/notify';
  import { peek } from '../lib/responseCache';
  import { match, navigate, route, setQuery } from '../lib/router.svelte';
  import { statusKind, statusLabel } from '../lib/status';
  import { tooltip } from '../lib/tooltip';
  import type { ApprovalAction } from '../models/ApprovalAction';
  import type { AttachmentConfig } from '../models/AttachmentConfig';
  import type { EmailApproval } from '../models/EmailApproval';
  import type { EmailPreview } from '../models/EmailPreview';
  import type { InboxEntry } from '../models/InboxEntry';
  import type { PagedResult } from '../models/PagedResult';
  import type { WorkflowHold } from '../models/WorkflowHold';
  import type { WorkflowHoldPreview } from '../models/WorkflowHoldPreview';

  type Tab = 'pending' | 'approved' | 'history';

  const LIST = '/api/email-approvals?pageSize=1000';
  const HOLDS = '/api/workflow-holds';
  const TABS: [Tab, string][] = [
    ['pending', 'Pending'],
    ['approved', 'Approved'],
    ['history', 'History'],
  ];
  const EMPTY: Record<Tab, string> = {
    pending: 'Nothing waits for approval.',
    approved: 'No approved emails wait to send.',
    history: 'No history yet.',
  };
  const tab = $derived(TABS.find(([t]) => t === match('/inbox/:tab', route.path)?.tab)?.[0] ?? 'pending');
  const open = $derived(route.query.get('open'));

  let approvals = $state<EmailApproval[]>(peek<PagedResult<EmailApproval>>(LIST)?.data ?? []);
  let holds = $state<WorkflowHold[]>(peek<WorkflowHold[]>(HOLDS) ?? []);
  let loaded = $state(peek(LIST) !== undefined && peek(HOLDS) !== undefined);
  const selected = new SvelteSet<string>();
  let preview = $state<EmailPreview | null>(null);
  let step = $state<WorkflowHoldPreview | null>(null);
  let action = $state<{ kind: ApprovalAction; guids: string[] } | null>(null);
  let note = $state('');
  let busy = $state(false);
  let dialog: HTMLDialogElement;
  let rows: HTMLElement;

  async function load() {
    const [list, steps] = await Promise.all([
      api.get<PagedResult<EmailApproval>>(LIST).catch((e) => {
        notify.fail(e, 'approvals');
        return { data: approvals } as PagedResult<EmailApproval>;
      }),
      api.get<WorkflowHold[]>(HOLDS).catch(() => holds),
    ]);
    approvals = list?.data ?? [];
    holds = steps ?? [];
    loaded = true;
  }

  $effect(() => {
    load();
    const timer = setInterval(load, 10000);
    return () => clearInterval(timer);
  });

  const kind = $derived(!open ? null : holds.some((h) => h.guid === open) ? 'step' : loaded ? 'email' : null);

  $effect(() => {
    const guid = open;
    preview = null;
    step = null;
    if (!guid || !kind) return;
    if (kind === 'step') {
      api
        .get<WorkflowHoldPreview>(`${HOLDS}/${guid}`)
        .then((data) => {
          if (open === guid) step = data;
        })
        .catch((e) => notify.fail(e));
      return;
    }
    api
      .get<EmailPreview>(`/api/email-approvals/${guid}/preview`)
      .then((data) => {
        if (open === guid) preview = { ...data, guid, status: approvals.find((a) => a.guid === guid)?.status ?? data?.status };
      })
      .catch((e) => notify.fail(e));
  });

  const emails = $derived(
    approvals.map((a): InboxEntry => ({
      guid: a.guid,
      kind: 'email',
      title: redacted(a.subject) ? 'Redacted' : a.subject || 'No subject',
      from: a.workflowName ?? 'Deleted workflow',
      at: (a.status === 'Approved' ? a.approvedAt : null) ?? a.createdAt,
      status: a.status,
      attachments: hasAttachments(a.attachmentConfig),
    })),
  );
  const steps = $derived(
    holds.map((h): InboxEntry => ({
      guid: h.guid,
      kind: 'step',
      title: h.request.title,
      from: h.workflowName ?? 'Deleted workflow',
      at: h.decidedAt ?? h.createdAt,
      status: h.status,
      attachments: false,
    })),
  );
  const newest = (a: InboxEntry, b: InboxEntry) => Date.parse(b.at) - Date.parse(a.at);
  const lists = $derived({
    pending: [...steps, ...emails].filter((e) => e.status === 'Pending').sort(newest),
    approved: emails.filter((e) => e.status === 'Approved'),
    history: [
      ...steps.filter((e) => e.status !== 'Pending'),
      ...emails.filter((e) => ['Sent', 'Failed', 'Rejected', 'Skipped'].includes(e.status)),
    ].sort(newest),
  });
  const current = $derived(lists[tab]);
  const selectable = $derived(current.filter((e) => e.kind === 'email'));
  const allSelected = $derived(selectable.length > 0 && selectable.every((a) => selected.has(a.guid)));

  const redacted = (v: string | null | undefined) => v === '[REDACTED]';

  function hasAttachments(config: string | null | undefined): boolean {
    if (!config || config === 'null') return false;
    try {
      const c: AttachmentConfig = JSON.parse(config);
      return (c.generatedAttachments || c.GeneratedAttachments || []).length > 0 || !!((c.enabled ?? c.Enabled) && (c.mode ?? c.Mode));
    } catch {
      return false;
    }
  }

  function toggle(guid: string) {
    if (selected.has(guid)) selected.delete(guid);
    else selected.add(guid);
  }

  function toggleAll() {
    const clear = allSelected;
    for (const a of selectable) {
      if (clear) selected.delete(a.guid);
      else selected.add(a.guid);
    }
  }

  async function select(index: number) {
    const next = current[Math.max(0, Math.min(current.length - 1, index))];
    if (!next) return;
    setQuery('open', next.guid);
    await tick();
    rows.querySelector<HTMLButtonElement>(`[data-guid="${next.guid}"]`)?.focus();
  }

  function onkeydown(e: KeyboardEvent) {
    if (e.key !== 'ArrowDown' && e.key !== 'ArrowUp') return;
    e.preventDefault();
    const index = current.findIndex((a) => a.guid === open);
    select(index + (e.key === 'ArrowDown' ? 1 : -1));
  }

  async function decide(approve: boolean) {
    if (!step) return;
    const guid = step.hold.guid;
    const index = current.findIndex((a) => a.guid === guid);
    busy = true;
    try {
      await api.post(`${HOLDS}/${guid}/${approve ? 'approve' : 'reject'}`);
      notify.success(approve ? 'Approved, the run goes on' : 'Rejected, the run takes the rejected path');
    } catch (e) {
      notify.fail(e);
    }
    busy = false;
    await advance(guid, index);
  }

  async function advance(guid: string, index: number) {
    await load();
    dispatchEvent(new Event('reef:approvals'));
    if (open !== guid) return;
    if (current.length) await select(index);
    else setQuery('open', null);
  }

  function ask(kind: ApprovalAction, guids: string[]) {
    action = { kind, guids };
    note = '';
    dialog.showModal();
  }

  const ACTION_TEXT: Record<ApprovalAction, { title: string; label: string; field: string; confirm: string }> = {
    approve: { title: 'Approve and send', label: 'Notes', field: 'notes', confirm: 'Approve and send' },
    reject: { title: 'Reject', label: 'Reason', field: 'reason', confirm: 'Reject' },
    skip: { title: 'Skip', label: 'Notes', field: 'notes', confirm: 'Skip' },
  };

  async function submit(e: SubmitEvent) {
    e.preventDefault();
    if (!action) return;
    busy = true;
    const { kind, guids } = action;
    const text = ACTION_TEXT[kind];
    const index = current.findIndex((a) => a.guid === open);
    let ok = 0;
    let failed = 0;
    for (const guid of guids) {
      try {
        await api.post(`/api/email-approvals/${guid}/${kind}`, { [text.field]: note.trim() || (guids.length > 1 ? `Bulk ${kind}` : null) });
        ok++;
        selected.delete(guid);
      } catch {
        failed++;
      }
    }
    busy = false;
    dialog.close();
    const verb = kind === 'approve' ? 'approved' : kind === 'reject' ? 'rejected' : 'skipped';
    if (ok) notify.success(`${ok} ${ok === 1 ? 'email' : 'emails'} ${verb}`);
    if (failed) notify.error(`${failed} ${failed === 1 ? 'email' : 'emails'} could not be ${verb}.`);
    if (open && guids.includes(open)) await advance(open, index);
    else {
      await load();
      dispatchEvent(new Event('reef:approvals'));
    }
  }
</script>

<div class="inbox">
  <section class="list" aria-labelledby="inbox-title">
    <h1 id="inbox-title">Inbox</h1>
    <div class="tabs" role="tablist">
      {#each TABS as [id, label] (id)}
        <button type="button" role="tab" aria-selected={tab === id} onclick={() => navigate(id === 'pending' ? '/inbox' : `/inbox/${id}`)}>
          {label} <span class="count">{lists[id].length}</span>
        </button>
      {/each}
    </div>
    {#if tab === 'pending' && selected.size}
      <div class="bulk">
        <input type="checkbox" aria-label="Select all" checked={allSelected} indeterminate={!allSelected} onchange={toggleAll} />
        <span>{selected.size} selected</span>
        <span class="spacer"></span>
        <button
          type="button"
          class="btn icon danger"
          aria-label="Reject selected"
          {@attach tooltip(() => 'Reject')}
          onclick={() => ask('reject', [...selected])}
        >
          <X size={15} />
        </button>
        <button
          type="button"
          class="btn icon primary"
          aria-label="Approve selected"
          {@attach tooltip(() => 'Approve and send')}
          onclick={() => ask('approve', [...selected])}
        >
          <Check size={15} />
        </button>
      </div>
    {/if}
    <ul class="rows" bind:this={rows}>
      {#each current as a, i (a.guid)}
        <li class={{ open: open === a.guid }}>
          {#if tab === 'pending' && a.kind === 'email'}
            <input type="checkbox" aria-label="Select email" checked={selected.has(a.guid)} onchange={() => toggle(a.guid)} />
          {:else if tab === 'pending'}
            <span class="box"></span>
          {/if}
          <button
            type="button"
            class="row"
            {onkeydown}
            data-guid={a.guid}
            aria-current={open === a.guid ? 'true' : undefined}
            onclick={() => select(i)}
          >
            <span class="line">
              <span class="subject">{a.title}</span>
              <span class="when" {@attach tooltip(() => formatDateTime(a.at))}>{formatRelative(a.at)}</span>
            </span>
            <span class="line sub">
              {#if tab === 'history'}<StatusMark kind={statusKind(a.status)} label={statusLabel(a.status)} />{/if}
              <span class="from">{a.kind === 'step' ? `Workflow paused · ${a.from}` : a.from}</span>
              {#if a.attachments}<Paperclip size={13} aria-label="Has attachments" />{/if}
            </span>
          </button>
        </li>
      {:else}
        {#if loaded}<li class="none">{EMPTY[tab]}</li>{/if}
      {/each}
    </ul>
  </section>
  <section class="pane" aria-label="Preview">
    {#if step}
      <StepPreview preview={step} {busy} ondecide={decide} />
    {:else if preview}
      <ApprovalPreview {preview} onact={(kind) => ask(kind, [preview!.guid])} />
    {:else if loaded}
      <p class="hint">
        {current.length
          ? 'Select an item to review it.'
          : 'Emails and paused workflow runs wait here until someone approves or rejects them.'}
      </p>
    {/if}
  </section>
</div>

<dialog bind:this={dialog} aria-labelledby="act-title">
  {#if action}
    <form onsubmit={submit}>
      <div class="dbody fields">
        <h2 id="act-title">
          {ACTION_TEXT[action.kind].title}{#if action.guids.length > 1}
            <span class="num">{action.guids.length}</span> emails{/if}
        </h2>
        {#if action.kind === 'skip'}<p class="muted">The email is not sent. The sync hash is committed to prevent duplicates.</p>{/if}
        {#if action.kind === 'approve'}<p class="muted">Approved emails are sent to their recipients.</p>{/if}
        <div class="field">
          <label for="act-note">{ACTION_TEXT[action.kind].label}</label><textarea id="act-note" rows="3" bind:value={note}></textarea>
        </div>
      </div>
      <div class="dfoot">
        <button type="button" class="btn" onclick={() => dialog.close()}>Cancel</button>
        <button type="submit" class="btn primary" aria-busy={busy}>{ACTION_TEXT[action.kind].confirm}</button>
      </div>
    </form>
  {/if}
</dialog>

<style>
  .inbox {
    flex: 1;
    min-height: 0;
    display: grid;
    grid-template-columns: 360px minmax(0, 1fr);
  }
  .list {
    display: flex;
    flex-direction: column;
    min-height: 0;
    padding: 32px 0 0;
    border-right: 1px solid var(--line);
    background: var(--bg);
  }
  h1 {
    font-size: 20px;
    font-weight: 600;
    padding: 0 20px 16px;
  }
  .tabs {
    padding: 0 20px;
  }
  .count {
    margin-left: 4px;
    color: var(--muted);
    font-variant-numeric: tabular-nums;
  }
  .bulk {
    display: flex;
    align-items: center;
    gap: 10px;
    padding: 8px 12px 8px 20px;
    border-bottom: 1px solid var(--line);
  }
  .spacer {
    flex: 1;
  }
  .rows {
    flex: 1;
    min-height: 0;
    overflow: auto;
    list-style: none;
    margin: 0;
    padding: 0;
  }
  .rows li {
    display: flex;
    align-items: flex-start;
    gap: 4px;
    padding-left: 20px;
    border-bottom: 1px solid var(--line);
  }
  .rows li > input {
    margin-top: 10px;
  }
  .rows li > .box {
    flex: none;
    width: 24px;
  }
  .rows li:hover {
    background: color-mix(in srgb, var(--ink) 4%, transparent);
  }
  .rows li.open {
    background: color-mix(in srgb, var(--ink) 8%, transparent);
  }
  .row {
    flex: 1;
    min-width: 0;
    display: flex;
    flex-direction: column;
    gap: 4px;
    padding: 12px 20px 12px 6px;
    border: 0;
    background: none;
    color: inherit;
    font: inherit;
    text-align: left;
    cursor: pointer;
    outline-offset: -2px;
  }
  .line {
    display: flex;
    align-items: center;
    gap: 8px;
    min-width: 0;
  }
  .subject,
  .from {
    flex: 1;
    min-width: 0;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }
  .subject {
    color: var(--ink);
    font-weight: 500;
  }
  .sub,
  .when {
    color: var(--muted);
    font-size: 12px;
  }
  .when {
    flex: none;
  }
  .none {
    padding: 20px;
    color: var(--muted);
  }
  .pane {
    min-height: 0;
    overflow: auto;
    background: var(--surface);
  }
  .hint {
    max-width: 360px;
    margin: 30vh auto 0;
    color: var(--muted);
    text-align: center;
  }
  .dbody {
    padding: 20px;
    min-width: 400px;
  }
  .dfoot {
    display: flex;
    justify-content: flex-end;
    gap: 8px;
    padding: 12px 20px;
    border-top: 1px solid var(--line);
  }
</style>
