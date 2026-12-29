<script lang="ts">
  import RetryLoad from '../RetryLoad.svelte';
  import { unsavedChanges } from '../../lib/unsavedChanges.svelte';
  import { Plus, RotateCw, Trash2 } from '@lucide/svelte';
  import CreatedKey from './CreatedKey.svelte';
  import SortButton from '../SortButton.svelte';
  import { sorting } from '../../lib/sorting.svelte';
  import StatusMark from '../StatusMark.svelte';
  import type { StatusKind } from '../StatusMark.svelte';
  import { api } from '../../lib/api';
  import type { ApiKey } from '../../models/ApiKey';
  import type { ApiKeyCreated } from '../../models/ApiKeyCreated';
  import { confirm } from '../../lib/confirm.svelte';
  import { fieldErrors } from '../../lib/fieldErrors.svelte';
  import { formatDateTime, parseDate } from '../../lib/format';
  import { notify } from '../../lib/notify';
  import { tooltip } from '../../lib/tooltip';

  let keys = $state<ApiKey[]>([]);
  let dialog: HTMLDialogElement;
  let name = $state('');
  let canWrite = $state(false);
  let expiresAt = $state('');
  let created = $state('');
  let createdTitle = $state('');
  const changes = unsavedChanges(() => [name, canWrite, expiresAt]);
  let busy = $state(false);
  const problems = fieldErrors();

  let loaded = $state(false);
  let failed = $state(false);

  async function load() {
    try {
      keys = await api.get<ApiKey[]>('/api/admin/api-keys');
      loaded = true;
      failed = false;
    } catch (e) {
      failed = !loaded;
      notify.fail(e, 'apikeys');
    }
  }

  $effect(() => {
    load();
  });

  function open() {
    name = '';
    canWrite = false;
    problems.clear();
    expiresAt = '';
    created = '';
    changes.markSaved();
    dialog.showModal();
  }

  async function cancel() {
    if (await changes.canDiscard()) dialog.close();
  }

  async function create(e: SubmitEvent) {
    e.preventDefault();
    problems.clear();
    busy = true;
    try {
      const r = await api.post<ApiKeyCreated>('/api/admin/api-keys', {
        name: name.trim(),
        permissions: JSON.stringify({ read: true, write: canWrite }),
        expiresAt: expiresAt ? new Date(expiresAt).toISOString() : null,
      });
      createdTitle = 'API key created';
      created = r.apiKey;
      changes.markSaved();
      await load();
    } catch (err) {
      problems.read(err);
      notify.fail(err, 'apikey-create');
    } finally {
      busy = false;
    }
  }

  async function rotate(k: ApiKey) {
    if (
      !(await confirm({
        title: `Rotate ${k.name}?`,
        message: 'The current key stops working immediately.',
        confirm: 'Rotate key',
        danger: true,
      }))
    )
      return;
    try {
      const r = await api.post<ApiKeyCreated>(`/api/admin/api-keys/${k.id}/rotate`);
      createdTitle = 'API key rotated';
      created = r.apiKey;
      dialog.showModal();
      await load();
    } catch (e) {
      notify.fail(e);
    }
  }

  async function remove(k: ApiKey) {
    if (
      !(await confirm({
        title: `Revoke ${k.name}?`,
        message: 'Requests with this key fail after revocation.',
        confirm: 'Revoke key',
        danger: true,
      }))
    )
      return;
    try {
      await api.del(`/api/admin/api-keys/${k.id}`);
      notify.success(`${k.name} revoked`);
      await load();
    } catch (e) {
      notify.fail(e);
    }
  }

  const expired = (k: ApiKey) => !!k.expiresAt && (parseDate(k.expiresAt)?.getTime() ?? Infinity) < Date.now();
  const STALE_AFTER = 7 * 24 * 60 * 60 * 1000;
  function status(k: ApiKey): { label: string; kind: StatusKind } {
    if (expired(k)) return { label: 'Expired', kind: 'off' };
    if (k.isActive === false) return { label: 'Off', kind: 'off' };
    const seen = parseDate(k.lastUsedAt ?? k.createdAt)?.getTime() ?? 0;
    return Date.now() - seen > STALE_AFTER ? { label: 'Stale', kind: 'stale' } : { label: 'Active', kind: 'ok' };
  }
  const sort = sorting('api-keys');
  const sorted = $derived(
    sort.apply(keys, {
      name: (r) => r.name,
      status: (r) => status(r).label,
      created: (r) => r.createdAt,
      expires: (r) => r.expiresAt,
      used: (r) => r.lastUsedAt,
    }),
  );
</script>

<div class="toolbar">
  <p class="muted">API keys authenticate scripts and integrations with the <strong>X-Api-Key</strong> header.</p>
  <span class="spacer"></span>
  <button type="button" class="btn primary" onclick={open}><Plus size={15} />New API key</button>
</div>
<div class="table-wrap">
  <table class="data">
    <thead>
      <tr>
        <th aria-sort={sort.aria('name')}><SortButton {sort} key="name" label="Name" /></th><th
          class="state"
          aria-sort={sort.aria('status')}
        >
          <SortButton {sort} key="status" label="Status" />
        </th><th class="date" aria-sort={sort.aria('created')}><SortButton {sort} key="created" label="Created" /></th><th
          class="date"
          aria-sort={sort.aria('expires')}
        >
          <SortButton {sort} key="expires" label="Expires" />
        </th><th class="date" aria-sort={sort.aria('used')}><SortButton {sort} key="used" label="Last used" /></th><th>
          <span class="sr">Actions</span>
        </th>
      </tr>
    </thead>
    <tbody>
      {#each sorted as k (k.id)}
        <tr>
          <td class="strong">{k.name}</td>
          <td>
            <span {@attach tooltip(() => (status(k).kind === 'stale' ? 'Not used for 7 days' : null))}><StatusMark {...status(k)} /></span>
          </td>
          <td class="time">{formatDateTime(k.createdAt)}</td>
          <td class="time">{k.expiresAt ? formatDateTime(k.expiresAt) : 'Never'}</td>
          <td class="time">{k.lastUsedAt ? formatDateTime(k.lastUsedAt) : 'Never'}</td>
          <td class="actions">
            {#if !expired(k)}<button
                type="button"
                class="btn ghost icon"
                aria-label="Rotate {k.name}"
                {@attach tooltip(() => 'Rotate')}
                onclick={() => rotate(k)}
              >
                <RotateCw size={15} />
              </button>{/if}
            <button
              type="button"
              class="btn ghost icon danger"
              aria-label="Revoke {k.name}"
              {@attach tooltip(() => 'Revoke')}
              onclick={() => remove(k)}
            >
              <Trash2 size={15} />
            </button>
          </td>
        </tr>
      {:else}
        <tr>
          <td colspan="6" class="empty">
            {#if failed}<RetryLoad what="API keys" onretry={load} />
            {:else if !loaded}Loading API keys
            {:else}No API keys{/if}
          </td>
        </tr>
      {/each}
    </tbody>
  </table>
</div>

<dialog
  onclose={() => changes.markSaved()}
  closedby={created ? 'none' : undefined}
  oncancel={(event) => {
    event.preventDefault();
    if (!created) void cancel();
  }}
  bind:this={dialog}
  aria-labelledby="key-title"
>
  {#if created}
    <CreatedKey id="key-title" title={createdTitle} value={created} ondone={() => dialog.close()} />
  {:else}
    <form onsubmit={create}>
      <div class="dbody fields">
        <h2 id="key-title">New API key</h2>
        <div class="field">
          <label for="k-name">Name</label><input id="k-name" bind:value={name} autocomplete="off" aria-invalid={problems.invalid('Name')} />
        </div>
        <label class="check"><input type="checkbox" role="switch" bind:checked={canWrite} />Change data and run workflows</label>
        <div class="field">
          <label for="k-exp" {@attach tooltip(() => 'Leave empty for a key without expiry')}>Expires</label><input
            id="k-exp"
            type="datetime-local"
            bind:value={expiresAt}
          />
        </div>
      </div>
      <div class="dfoot">
        <button type="button" class="btn" onclick={cancel}>Cancel</button>
        <button type="submit" class="btn primary" aria-busy={busy}>Create key</button>
      </div>
    </form>
  {/if}
</dialog>

<style>
  .state {
    width: 15%;
  }
  .date {
    width: 18%;
  }
  .spacer {
    flex: 1;
  }
  .strong {
    font-weight: 500;
  }
  .dbody {
    padding: 20px;
    min-width: 420px;
  }
  .dfoot {
    display: flex;
    justify-content: flex-end;
    gap: 8px;
    padding: 12px 20px;
    border-top: 1px solid var(--line);
  }
</style>
