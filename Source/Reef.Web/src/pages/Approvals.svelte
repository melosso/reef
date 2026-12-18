<script lang="ts">
  import { Check, Paperclip, X } from '@lucide/svelte';
  import { tick } from 'svelte';
  import { SvelteSet } from 'svelte/reactivity';
  import ApprovalPreview from '../components/ApprovalPreview.svelte';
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
  import type { PagedResult } from '../models/PagedResult';

  type Tab = 'pending' | 'approved' | 'history';

  const LIST = '/api/email-approvals?pageSize=1000';
  const TABS: [Tab, string][] = [
    ['pending', 'Pending'],
    ['approved', 'Approved'],
    ['history', 'History'],
  ];
  const EMPTY: Record<Tab, string> = {
    pending: 'No emails wait for approval.',
    approved: 'No approved emails wait to send.',
    history: 'No history yet.',
  };
  const tab = $derived(TABS.find(([t]) => t === match('/approvals/:tab', route.path)?.tab)?.[0] ?? 'pending');
  const open = $derived(route.query.get('open'));

  let approvals = $state<EmailApproval[]>(peek<PagedResult<EmailApproval>>(LIST)?.data ?? []);
  let loaded = $state(peek(LIST) !== undefined);
  const selected = new SvelteSet<string>();
  let preview = $state<EmailPreview | null>(null);
  let action = $state<{ kind: ApprovalAction; guids: string[] } | null>(null);
  let note = $state('');
  let busy = $state(false);
  let dialog: HTMLDialogElement;
  let rows: HTMLElement;

  async function load() {
    const list = await api.get<PagedResult<EmailApproval>>(LIST).catch((e) => {
      notify.fail(e, 'approvals');
      return { data: approvals } as PagedResult<EmailApproval>;
    });
    approvals = list?.data ?? [];
    loaded = true;
  }

  $effect(() => {
    load();
    const timer = setInterval(load, 10000);
    return () => clearInterval(timer);
  });

  $effect(() => {
    const guid = open;
    if (!guid) {
      preview = null;
      return;
    }
    api
      .get<EmailPreview>(`/api/email-approvals/${guid}/preview`)
      .then((data) => {
        if (open === guid) preview = { ...data, guid, status: approvals.find((a) => a.guid === guid)?.status ?? data?.status };
      })
      .catch((e) => notify.fail(e));
  });

  const lists = $derived({
    pending: approvals.filter((a) => a.status === 'Pending'),
    approved: approvals.filter((a) => a.status === 'Approved'),
    history: approvals.filter((a) => ['Sent', 'Failed', 'Rejected', 'Skipped'].includes(a.status)),
  });
  const current = $derived(lists[tab]);
  const allSelected = $derived(current.length > 0 && current.every((a) => selected.has(a.guid)));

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
    for (const a of current) {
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
    await load();
    dispatchEvent(new Event('reef:approvals'));
    if (open && guids.includes(open)) {
      if (current.length) await select(index);
      else setQuery('open', null);
    }
  }
</script>

<div class="inbox">
  <section class="list" aria-labelledby="inbox-title">
    <h1 id="inbox-title">Approvals</h1>
    <div class="tabs" role="tablist">
      {#each TABS as [id, label] (id)}
        <button
          type="button"
          role="tab"
          aria-selected={tab === id}
          onclick={() => navigate(id === 'pending' ? '/approvals' : `/approvals/${id}`)}
        >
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
          use:tooltip={'Reject'}
          onclick={() => ask('reject', [...selected])}
        >
          <X size={15} />
        </button>
        <button
          type="button"
          class="btn icon primary"
          aria-label="Approve selected"
          use:tooltip={'Approve and send'}
          onclick={() => ask('approve', [...selected])}
        >
          <Check size={15} />
        </button>
      </div>
    {/if}
    <ul class="rows" bind:this={rows}>
      {#each current as a, i (a.guid)}
        <li class:open={open === a.guid}>
          {#if tab === 'pending'}
            <input type="checkbox" aria-label="Select email" checked={selected.has(a.guid)} onchange={() => toggle(a.guid)} />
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
              <span class="subject">{redacted(a.subject) ? 'Redacted' : a.subject || 'No subject'}</span>
              <span class="when" use:tooltip={formatDateTime(tab === 'approved' ? a.approvedAt : a.createdAt)}>
                {formatRelative(tab === 'approved' ? a.approvedAt : a.createdAt)}
              </span>
            </span>
            <span class="line sub">
              {#if tab === 'history'}<StatusMark kind={statusKind(a.status)} label={statusLabel(a.status)} />{/if}
              <span class="from">{a.workflowName ?? 'Deleted workflow'}</span>
              {#if hasAttachments(a.attachmentConfig)}<Paperclip size={13} aria-label="Has attachments" />{/if}
            </span>
          </button>
        </li>
      {:else}
        {#if loaded}<li class="none">{EMPTY[tab]}</li>{/if}
      {/each}
    </ul>
  </section>
  <section class="pane" aria-label="Email">
    {#if preview}
      <ApprovalPreview {preview} onact={(kind) => ask(kind, [preview!.guid])} />
    {:else if loaded}
      <p class="hint">
        {current.length
          ? 'Select an email to review it.'
          : 'Emails from steps that require approval wait here until someone sends or rejects them.'}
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
    margin-top: 14px;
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
