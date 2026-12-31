<script lang="ts">
  import RetryLoad from '../components/RetryLoad.svelte';
  import { STORED_HINT } from '../lib/storedSecret';
  import { Pencil, Plus, Trash2 } from '@lucide/svelte';
  import Page from '../components/Page.svelte';
  import Sheet from '../components/Sheet.svelte';
  import SortButton from '../components/SortButton.svelte';
  import StrokeBackground from '../components/StrokeBackground.svelte';
  import { api, ApiError, type FieldError } from '../lib/api';
  import { confirm } from '../lib/confirm.svelte';
  import { detailRoute } from '../lib/detailRoute.svelte';
  import { formatDateTime, formatRelative } from '../lib/format';
  import { overviewTabs } from '../lib/nav';
  import { notify } from '../lib/notify';
  import { peek } from '../lib/responseCache';
  import { sorting } from '../lib/sorting.svelte';
  import { tooltip } from '../lib/tooltip';
  import { unsavedChanges } from '../lib/unsavedChanges.svelte';
  import type { ConnectionTestResult } from '../models/ConnectionTestResult';
  import { hostName, type Secret } from '../models/Secret';

  const TYPES: Record<string, string> = {
    Bearer: 'Bearer token',
    Basic: 'Basic',
    ApiKey: 'API key in a header',
    ApiKeyQuery: 'API key in the URL',
    ConnectionPassword: 'Connection password',
    SshPassword: 'SSH password',
    SshKey: 'SSH private key',
  };

  interface Form {
    id?: string;
    name: string;
    type: string;
    value: string;
    host: string;
    keyName: string;
    passphrase: string;
  }

  let secrets = $state<Secret[]>(peek('/api/secrets') ?? []);
  let loaded = $state(peek('/api/secrets') !== undefined);
  let failed = $state(false);
  let search = $state('');
  let form = $state<Form | null>(null);
  const changes = unsavedChanges(() => form);
  let saving = $state(false);
  let testing = $state(false);
  let errors = $state<FieldError[]>([]);

  async function load() {
    try {
      secrets = await api.get<Secret[]>('/api/secrets');
      loaded = true;
      failed = false;
    } catch (e) {
      failed = !loaded;
      notify.fail(e, 'secrets');
    }
  }

  $effect(() => {
    load();
  });

  const records = detailRoute('/secrets', { create, edit, dismiss });
  const invalid = (field: string) => (errors.some((x) => x.field === field) ? 'true' : undefined);

  const ssh = $derived(form?.type === 'SshPassword' || form?.type === 'SshKey');

  const visible = $derived(
    secrets.filter((s) => [s.name, TYPES[s.type], s.host].some((v) => v?.toLowerCase().includes(search.trim().toLowerCase()))),
  );
  const sort = sorting('secrets');
  const sorted = $derived(
    sort.apply(visible, { name: (s) => s.name, type: (s) => TYPES[s.type], host: (s) => hostName(s.host), updated: (s) => s.updatedAt }),
  );

  function create() {
    form = { name: '', type: 'Bearer', value: '', host: '', keyName: '', passphrase: '' };
    changes.markSaved();
  }

  async function edit(id: string) {
    try {
      const s = await api.get<Secret>(`/api/secrets/${id}`);
      form = { id: s.id, name: s.name, type: s.type, value: '', host: hostName(s.host), keyName: s.keyName ?? '', passphrase: '' };
      changes.markSaved();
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

  function finish() {
    changes.markSaved();
    close();
  }

  async function save(e: SubmitEvent) {
    e.preventDefault();
    if (!form) return;
    saving = true;
    try {
      const { id, ...body } = form;
      if (id) await api.put(`/api/secrets/${id}`, body);
      else await api.post('/api/secrets', body);
      notify.success(`${form.name} saved`, { key: 'secret-save' });
      finish();
      await load();
    } catch (err) {
      errors = err instanceof ApiError ? err.errors : [];
      notify.fail(err, 'secret-save');
    } finally {
      saving = false;
    }
  }

  async function test(f: Form) {
    testing = true;
    try {
      const result = await api.post<ConnectionTestResult>(`/api/secrets/${f.id}/test`);
      if (result.success) notify.success(`${f.name} reachable in ${result.responseTimeMs} ms`, { key: 'secret-test' });
      else notify.error(`Connection test failed. ${result.message ?? ''}`.trim(), { key: 'secret-test' });
    } catch (e) {
      notify.fail(e, 'secret-test');
    } finally {
      testing = false;
    }
  }

  async function remove(s: { id: string; name: string }) {
    const ok = await confirm({
      title: `Delete ${s.name}?`,
      message: 'Deleted secrets cannot be restored.',
      confirm: 'Delete secret',
      danger: true,
    });
    if (!ok) return;
    try {
      await api.del(`/api/secrets/${s.id}`);
      notify.success(`${s.name} deleted`);
      if (form?.id === s.id) finish();
      await load();
    } catch (e) {
      notify.fail(e);
    }
  }
</script>

<Page crumbs={[{ label: 'Overview' }, { label: 'Secrets' }]} tabs={overviewTabs}>
  {#snippet actions()}
    <button type="button" class="btn primary" onclick={() => records.open('new')}><Plus size={15} />New secret</button>
  {/snippet}
  <div class="page-body">
    <div class="toolbar">
      <input type="search" placeholder="Search name, type or host" aria-label="Search secrets" bind:value={search} />
      <span class="spacer"></span>
      <span class="muted"><span class="num">{visible.length}</span> of <span class="num">{secrets.length}</span></span>
    </div>
    <div class="table-wrap">
      <table class="data">
        <thead>
          <tr>
            <th aria-sort={sort.aria('name')}><SortButton {sort} key="name" label="Name" /></th>
            <th aria-sort={sort.aria('type')}><SortButton {sort} key="type" label="Type" /></th>
            <th aria-sort={sort.aria('host')}><SortButton {sort} key="host" label="Allowed host" /></th>
            <th class="secondary" aria-sort={sort.aria('updated')}><SortButton {sort} key="updated" label="Updated" /></th>
            <th><span class="sr">Actions</span></th>
          </tr>
        </thead>
        <tbody>
          {#each sorted as s (s.id)}
            <tr
              class="clickable"
              onclick={(e) => {
                if (!(e.target as Element).closest('button')) records.open(s.id);
              }}
            >
              <td class="strong">{s.name}</td>
              <td>{TYPES[s.type] ?? s.type}</td>
              <td>{hostName(s.host)}</td>
              <td class="secondary">
                <span {@attach tooltip(() => formatDateTime(s.updatedAt))}>{formatRelative(s.updatedAt)}</span>
              </td>
              <td class="actions">
                <button
                  type="button"
                  class="btn ghost icon"
                  aria-label="Edit {s.name}"
                  {@attach tooltip(() => 'Edit')}
                  onclick={() => records.open(s.id)}
                >
                  <Pencil size={15} />
                </button>
                <button
                  type="button"
                  class="btn ghost icon danger"
                  aria-label="Delete {s.name}"
                  {@attach tooltip(() => 'Delete')}
                  onclick={() => remove(s)}
                >
                  <Trash2 size={15} />
                </button>
              </td>
            </tr>
          {:else}
            <tr>
              <td colspan="5" class="empty">
                {#if failed}<RetryLoad what="secrets" onretry={load} />
                {:else if !loaded}Loading secrets
                {:else if secrets.length === 0}
                  <div class="empty-state">
                    <StrokeBackground subtle />
                    <h2>No secrets</h2>
                    <p>Save an API key, token or password once and use it in Fetch steps and connection strings.</p>
                    <button type="button" class="btn primary" onclick={() => records.open('new')}>New secret</button>
                  </div>
                {:else}No secret matches the search.{/if}
              </td>
            </tr>
          {/each}
        </tbody>
      </table>
    </div>
  </div>
</Page>

{#if form}
  <Sheet title={form.id ? form.name || 'Secret' : 'New secret'} onclose={close}>
    <form id="secret-form" class="fields" onsubmit={save}>
      <div class="field">
        <label for="s-name">Name</label>
        <input id="s-name" autocomplete="off" bind:value={form.name} aria-invalid={invalid('Name')} />
      </div>
      <div class="field">
        <label for="s-type">Type</label>
        <select id="s-type" bind:value={form.type} aria-invalid={invalid('Type')}>
          {#each Object.entries(TYPES) as [value, label] (value)}<option {value}>{label}</option>{/each}
        </select>
      </div>
      {#if ssh}
        <div class="field">
          <label for="s-user">User name</label>
          <input id="s-user" autocomplete="off" spellcheck="false" bind:value={form.keyName} aria-invalid={invalid('KeyName')} />
        </div>
      {/if}
      {#if form.type === 'ApiKey' || form.type === 'ApiKeyQuery'}
        <div class="field">
          <label for="s-key">{form.type === 'ApiKey' ? 'Header name' : 'Parameter name'}</label>
          <input
            id="s-key"
            autocomplete="off"
            spellcheck="false"
            placeholder={form.type === 'ApiKey' ? 'X-Api-Key' : 'api_key'}
            bind:value={form.keyName}
            aria-invalid={invalid('KeyName')}
          />
        </div>
      {/if}
      <div class="field">
        <label for="s-value">{form.type === 'SshKey' ? 'Private key' : 'Value'}</label>
        {#if form.type === 'SshKey'}
          <textarea
            id="s-value"
            rows="6"
            autocomplete="off"
            spellcheck="false"
            placeholder={form.id ? STORED_HINT : '-----BEGIN OPENSSH PRIVATE KEY-----'}
            bind:value={form.value}
            aria-invalid={invalid('Value')}></textarea>
        {:else}
          <input
            id="s-value"
            type="password"
            autocomplete="new-password"
            placeholder={form.id ? STORED_HINT : form.type === 'Basic' ? 'user:password' : ''}
            bind:value={form.value}
            aria-invalid={invalid('Value')}
          />
        {/if}
      </div>
      {#if form.type === 'SshKey'}
        <div class="field">
          <label for="s-passphrase">Passphrase</label>
          <input
            id="s-passphrase"
            type="password"
            autocomplete="new-password"
            bind:value={form.passphrase}
            aria-invalid={invalid('Passphrase')}
            {@attach tooltip(() => 'Leave empty for a key without a passphrase')}
          />
        </div>
      {/if}
      <div class="field">
        <label for="s-host">Allowed host</label>
        <input
          id="s-host"
          autocomplete="off"
          spellcheck="false"
          placeholder={ssh ? 'server.example.com:22' : form.type === 'ConnectionPassword' ? 'db.example.com' : 'api.example.com'}
          bind:value={form.host}
          aria-invalid={invalid('Host')}
          {@attach tooltip(() =>
            form?.type === 'ConnectionPassword'
              ? 'Reef sends this secret to no other host. Separate hosts with a comma'
              : ssh
                ? 'Reef sends this secret to no other host. Default port: 22'
                : 'Reef sends this secret to no other host. Uses https unless you type http://',
          )}
        />
      </div>
    </form>
    {#snippet footer()}
      {#if form?.id}
        <button type="button" class="btn danger" onclick={() => remove({ id: form!.id!, name: form!.name })}>Delete</button>
      {/if}
      <span class="grow"></span>
      {#if form?.id && ssh}
        <button type="button" class="btn" aria-busy={testing} onclick={() => test(form!)}>Test connection</button>
      {/if}
      <button type="submit" form="secret-form" class="btn primary" aria-busy={saving}>Save</button>
    {/snippet}
  </Sheet>
{/if}

<style>
  .strong {
    font-weight: 500;
  }
  .grow {
    flex: 1;
  }
</style>
