<script lang="ts">
  import { Check, Inbox as InboxIcon, Paperclip, X } from '@lucide/svelte';
  import { tick } from 'svelte';
  import { SvelteSet } from 'svelte/reactivity';
  import ApprovalPreview from '../components/ApprovalPreview.svelte';
  import Pager from '../components/Pager.svelte';
  import PanelGrip from '../components/PanelGrip.svelte';
  import StepPreview from '../components/StepPreview.svelte';
  import StatusMark from '../components/StatusMark.svelte';
  import { api, ApiError, request } from '../lib/api';
  import { formatDateTime, formatNumber, formatRelative } from '../lib/format';
  import { notify } from '../lib/notify';
  import { urlPaging } from '../lib/paging.svelte';
  import { panelWidth } from '../lib/panelWidth';
  import { match, navigate, route, setQuery } from '../lib/router.svelte';
  import { statusKind, statusLabel } from '../lib/status';
  import { tooltip } from '../lib/tooltip';
  import type { ApprovalAction } from '../models/ApprovalAction';
  import type { EmailPreview } from '../models/EmailPreview';
  import type { InboxPage } from '../models/InboxPage';
  import type { WorkflowHoldPreview } from '../models/WorkflowHoldPreview';

  type Tab = 'pending' | 'approved' | 'history';

  const listWidth = panelWidth('reef.inboxWidth');
  let chosenWidth = $state(listWidth.load());
  let inbox: HTMLElement;

  function resizeList(width: number | null) {
    chosenWidth = width === null ? null : Math.max(320, Math.min(width, inbox.clientWidth - 340));
    listWidth.save(chosenWidth);
  }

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

  const paging = urlPaging(25);
  const url = $derived(`/api/inbox?tab=${tab}&page=${paging.page}&pageSize=${paging.size}`);
  let result = $state<InboxPage | null>(null);
  const loaded = $derived(result !== null);
  const current = $derived(result?.data ?? []);
  const counts = $derived(result?.counts ?? { pending: 0, approved: 0, history: 0 });
  $effect(() => {
    document.title = 'Inbox · Reef';
  });
  let sequence = 0;
  let loadFailed = $state(false);
  const selected = new SvelteSet<string>();
  let preview = $state<EmailPreview | null>(null);
  let step = $state<WorkflowHoldPreview | null>(null);
  let action = $state<{ kind: ApprovalAction; guids: string[] } | null>(null);
  let note = $state('');
  let busy = $state(false);
  let dialog: HTMLDialogElement;
  let rows: HTMLElement;

  async function load() {
    const id = ++sequence;
    const source = url;
    try {
      const page = await request<InboxPage>('GET', source);
      if (id !== sequence || source !== url) return;
      if (loadFailed) notify.success('Inbox updated', { key: 'approvals' });
      loadFailed = false;
      result = page;
      if (page.pageSize !== paging.size) paging.size = page.pageSize;
      if (page.page !== paging.page) paging.page = page.page;
      for (const guid of selected) {
        if (!page.data.some((item) => item.guid === guid)) selected.delete(guid);
      }
    } catch (e) {
      if (id !== sequence || source !== url) return;
      loadFailed = true;
      if (e instanceof ApiError && e.status === 404) {
        notify.error('Inbox API unavailable', {
          key: 'approvals',
          description: 'Check that the Reef backend is running the latest build.',
          action: { label: 'Retry', onClick: load },
        });
      } else notify.fail(e, 'approvals');
    }
  }

  $effect(() => {
    selected.clear();
    result = null;
    rows.scrollTop = 0;
    load();
    const timer = setInterval(() => {
      if (!document.hidden) void load();
    }, 10000);
    return () => {
      clearInterval(timer);
      sequence++;
    };
  });

  function changePage(page: number) {
    setQuery('open', null);
    paging.page = page;
  }

  function changeSize(size: number) {
    setQuery('open', null);
    paging.size = size;
  }

  const kind = $derived(current.find((item) => item.guid === open)?.kind);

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
        if (open === guid) preview = { ...data, guid, status: current.find((a) => a.guid === guid)?.status ?? data?.status };
      })
      .catch((e) => notify.fail(e));
  });

  const selectable = $derived(current.filter((e) => e.kind === 'email'));
  const allSelected = $derived(selectable.length > 0 && selectable.every((a) => selected.has(a.guid)));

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
    let reason: string | undefined;
    for (const guid of guids) {
      try {
        await api.post(`/api/email-approvals/${guid}/${kind}`, { [text.field]: note.trim() || (guids.length > 1 ? `Bulk ${kind}` : null) });
        ok++;
        selected.delete(guid);
      } catch (error) {
        failed++;
        reason ??= error instanceof Error ? error.message : undefined;
      }
    }
    busy = false;
    dialog.close();
    const verb = kind === 'approve' ? 'approved' : kind === 'reject' ? 'rejected' : 'skipped';
    if (ok) notify.success(`${ok} ${ok === 1 ? 'email' : 'emails'} ${verb}`);
    if (failed) notify.error(`${failed} ${failed === 1 ? 'email' : 'emails'} could not be ${verb}`, { description: reason });
    if (open && guids.includes(open)) await advance(open, index);
    else {
      await load();
      dispatchEvent(new Event('reef:approvals'));
    }
  }
</script>

<div class="inbox" bind:this={inbox} style:--list-width={chosenWidth === null ? null : `${chosenWidth}px`}>
  <section class="list" aria-labelledby="inbox-title">
    <PanelGrip edge="right" label="Resize inbox list" onresize={resizeList} />
    <h1 id="inbox-title">Inbox</h1>
    <div class="tabs" role="tablist">
      {#each TABS as [id, label] (id)}
        <button type="button" role="tab" aria-selected={tab === id} onclick={() => navigate(id === 'pending' ? '/inbox' : `/inbox/${id}`)}>
          {label}
          <span class="count" {@attach tooltip(() => (counts[id] > 999 ? formatNumber(counts[id]) : null))}>
            {loaded ? (counts[id] > 999 ? '999+' : counts[id]) : '–'}
          </span>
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
              <span class="from">{a.kind === 'step' ? `Workflow paused. Reason: ${a.from}` : a.from}</span>
              {#if a.attachments}<Paperclip size={13} aria-label="Has attachments" />{/if}
            </span>
          </button>
        </li>
      {:else}
        {#if loaded}
          <li class="none">{EMPTY[tab]}</li>
        {:else if loadFailed}
          <li class="none"><button class="btn" type="button" onclick={load}>Retry loading inbox</button></li>
        {/if}
      {/each}
    </ul>
    {#if result && counts[tab] > 25}
      <div class="paging">
        <Pager
          compact
          bind:page={() => paging.page, changePage}
          bind:pageSize={() => paging.size, changeSize}
          total={counts[tab]}
          pages={result.totalPages}
        />
      </div>
    {/if}
  </section>
  <section class="pane" aria-label="Preview">
    {#if step}
      <StepPreview preview={step} {busy} ondecide={decide} />
    {:else if preview}
      <ApprovalPreview {preview} onact={(kind) => ask(kind, [preview!.guid])} />
    {:else if loaded}
      <div class="hint">
        <InboxIcon size={40} strokeWidth={1.25} aria-hidden="true" />
        <h2>{current.length ? 'Nothing selected' : 'It’s empty over here.'}</h2>
        <p>{current.length ? 'Select an item to review it.' : EMPTY[tab]}</p>
      </div>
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
        {#if action.kind === 'skip'}<p class="muted">This email will not be sent.</p>{/if}
        {#if action.kind === 'approve'}<p class="muted">These emails are sent on approval.</p>{/if}
        <ul class="targets">
          {#each current.filter((item) => action!.guids.includes(item.guid)) as item (item.guid)}
            <li>
              {item.title}
              <span class="muted">to {item.recipients === '[REDACTED]' ? 'Redacted' : (item.recipients ?? 'no recipient')}</span>
            </li>
          {/each}
        </ul>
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
  .targets {
    max-height: 160px;
    margin: 0;
    padding: 0;
    overflow: auto;
    overflow-wrap: anywhere;
    list-style: none;
  }
  .inbox {
    flex: 1;
    min-height: 0;
    display: grid;
    grid-template-columns: clamp(320px, var(--list-width, 360px), 100% - 340px) minmax(0, 1fr);
  }
  .list {
    position: relative;
    min-width: 0;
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
  .paging {
    padding: 10px 12px;
    border-top: 1px solid var(--line);
  }
  .tabs {
    gap: clamp(8px, 3%, 20px);
    overflow-x: auto;
    white-space: nowrap;
    padding: 0 12px 0 20px;
  }
  .count {
    font-size: 12px;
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
  .row:first-child {
    padding-left: 0;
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
    min-height: 100%;
    display: flex;
    flex-direction: column;
    align-items: center;
    justify-content: center;
    gap: 6px;
    padding: 24px;
    color: var(--muted);
    text-align: center;
  }
  .hint h2 {
    margin-top: 8px;
    color: var(--soft);
    font-weight: 500;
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
