<script lang="ts">
  import RetryLoad from '../components/RetryLoad.svelte';
  import { peek } from '../lib/responseCache';
  import { overviewTabs } from '../lib/nav';
  import { Pencil, Plus, Trash2 } from '@lucide/svelte';
  import StrokeBackground from '../components/StrokeBackground.svelte';
  import Page from '../components/Page.svelte';
  import SecretSelect from '../components/SecretSelect.svelte';
  import Sheet from '../components/Sheet.svelte';
  import SortButton from '../components/SortButton.svelte';
  import { sorting } from '../lib/sorting.svelte';
  import StatusMark from '../components/StatusMark.svelte';
  import { api, ApiError, type FieldError } from '../lib/api';
  import { confirm } from '../lib/confirm.svelte';
  import { formatDateTime, formatRelative } from '../lib/format';
  import { insertSecret } from '../lib/insertSecret';
  import { notify } from '../lib/notify';
  import { detailRoute } from '../lib/detailRoute.svelte';
  import { tooltip } from '../lib/tooltip';
  import { unsavedChanges } from '../lib/unsavedChanges.svelte';
  import { usesRecords, type Connection } from '../models/Connection';
  import type { ConnectionTestResult } from '../models/ConnectionTestResult';

  const TYPES: Record<string, string> = {
    SqlServer: 'SQL Server',
    MySQL: 'MySQL',
    PostgreSQL: 'PostgreSQL',
    Sqlite: 'SQLite',
    Baseport: 'Baseport',
    TrailBase: 'TrailBase',
    RabbitMQ: 'RabbitMQ',
    Kafka: 'Kafka',
  };
  const EXAMPLES: Record<string, string> = {
    SqlServer: 'Server=localhost;Database=mydb;User Id=sa;Password=***;TrustServerCertificate=True;',
    MySQL: 'Server=localhost;Port=3306;Database=mydb;User=root;Password=***;',
    PostgreSQL: 'Host=localhost;Database=mydb;Username=postgres;Password=***;',
    Sqlite: 'Data Source=/path/to/staging.db',
    RabbitMQ: 'amqp://user:***@localhost:5672/',
    Kafka: 'Servers=localhost:9092;Username=reef;Password=***;Mechanism=PLAIN;Encryption=true',
  };

  interface Form {
    id?: string;
    name: string;
    type: string;
    connectionString: string;
    url: string;
    table: string;
    token: string;
    tags: string;
    isActive: boolean;
  }

  let connections = $state<Connection[]>(peek('/api/connections') ?? []);
  let loaded = $state(peek('/api/connections') !== undefined);
  let failed = $state(false);
  let search = $state('');
  let tag = $state('');
  let form = $state<Form | null>(null);
  const changes = unsavedChanges(() => form);
  let busy = $state<string | null>(null);
  let stringBox = $state<HTMLTextAreaElement>();

  async function load() {
    try {
      connections = await api.get<Connection[]>('/api/connections');
      loaded = true;
      failed = false;
    } catch (e) {
      failed = !loaded;
      notify.fail(e, 'connections');
    }
  }

  $effect(() => {
    load();
  });

  const records = detailRoute('/connections', { create, edit, dismiss });

  const tags = $derived(
    [
      ...new Set(
        connections.flatMap((c) =>
          (c.tags ?? '')
            .split(',')
            .map((t: string) => t.trim())
            .filter(Boolean),
        ),
      ),
    ].sort(),
  );
  const visible = $derived(
    connections.filter((c) => {
      const term = search.trim().toLowerCase();
      const cTags = (c.tags ?? '').split(',').map((t: string) => t.trim());
      return (
        (!term ||
          [c.name, TYPES[c.type] ?? c.type, c.tags].some((v) =>
            String(v ?? '')
              .toLowerCase()
              .includes(term),
          )) &&
        (!tag || cTags.includes(tag))
      );
    }),
  );

  function create() {
    form = { url: '', table: '', token: '', name: '', type: 'SqlServer', connectionString: '', tags: '', isActive: true };
    changes.markSaved();
  }

  async function edit(id: string) {
    try {
      const c = await api.get<Connection>(`/api/connections/${id}`);
      form = {
        url: '',
        table: '',
        token: '',
        id: c.id,
        name: c.name,
        type: c.type,
        connectionString: c.connectionString ?? '',
        tags: c.tags ?? '',
        isActive: c.isActive,
      };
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

  function connectionString(f: Form) {
    if (!usesRecords(f.type)) return f.connectionString;
    if (f.id && !f.url && !f.table && !f.token) return '';
    const quote = (value: string) => `"${value.replaceAll('"', '""')}"`;
    return `Url=${quote(f.url)};Table=${quote(f.table)};Token=${quote(f.token)}`;
  }

  async function test(f: Form, quiet = false) {
    busy = 'test';
    try {
      const result = await api.post<ConnectionTestResult>('/api/connections/test', {
        type: f.type,
        connectionString: connectionString(f),
        ...(f.id ? { connectionId: f.id } : {}),
      });
      if (result?.success)
        notify.success(`${f.name || 'Connection'} reachable in ${result.responseTimeMs} ms`, { key: `conn-test-${f.id ?? 'new'}` });
      else
        notify[quiet ? 'warning' : 'error'](`Connection test failed. ${result?.message ?? ''}`.trim(), {
          key: `conn-test-${f.id ?? 'new'}`,
        });
      await load();
    } catch (e) {
      notify.fail(e, `conn-test-${f.id ?? 'new'}`);
    } finally {
      busy = null;
    }
  }

  let errors = $state<FieldError[]>([]);
  const invalid = (field: string) => (errors.some((x) => x.field === field) ? 'true' : undefined);

  async function save(e: SubmitEvent) {
    e.preventDefault();
    if (!form) return;
    busy = 'save';
    try {
      const body = {
        name: form.name,
        type: form.type,
        connectionString: connectionString(form),
        tags: form.tags,
        isActive: form.isActive,
        hash: '',
      };
      const saved = form.id
        ? await api.put<Connection>(`/api/connections/${form.id}`, body)
        : await api.post<Connection>('/api/connections', body);
      errors = [];
      notify.success(`${form.name} saved`, { key: 'conn-save' });
      const created = !form.id;
      const snapshot = { ...form, id: saved?.id ?? form.id };
      finish();
      await load();
      if (created) test(snapshot, true);
    } catch (err) {
      errors = err instanceof ApiError ? err.errors : [];
      notify.fail(err, 'conn-save');
    } finally {
      busy = null;
    }
  }

  async function toggle() {
    if (!form?.id) return;
    const off = form.isActive;
    if (
      !(await confirm({
        title: `Turn ${off ? 'off' : 'on'} ${form.name}?`,
        message: off
          ? 'Workflows that use this connection will fail until you turn it on.'
          : 'The connection becomes available to workflows.',
        confirm: off ? 'Turn off' : 'Turn on',
        danger: off,
      }))
    )
      return;
    try {
      const current = await api.get<Connection>(`/api/connections/${form.id}`);
      await api.put(`/api/connections/${form.id}`, { ...current, isActive: !off });
      notify.success(`${form.name} turned ${off ? 'off' : 'on'}`);
      finish();
      await load();
    } catch (e) {
      notify.fail(e);
    }
  }

  async function remove(c: { id: string; name: string }) {
    if (
      !(await confirm({
        title: `Delete ${c.name}?`,
        message: 'Deleted connections cannot be restored.',
        confirm: 'Delete connection',
        danger: true,
      }))
    )
      return;
    try {
      await api.del(`/api/connections/${c.id}`);
      notify.success(`${c.name} deleted`);
      if (form?.id === c.id) finish();
      await load();
    } catch (e) {
      notify.fail(e);
    }
  }
  const sort = sorting('connections');
  const sorted = $derived(
    sort.apply(visible, {
      name: (r) => r.name,
      type: (r) => TYPES[r.type] ?? r.type,
      tags: (r) => r.tags,
      tested: (r) => r.lastTestedAt,
      status: (r) => Number(!r.isActive),
    }),
  );
</script>

<Page crumbs={[{ label: 'Overview' }, { label: 'Connections' }]} tabs={overviewTabs}>
  {#snippet actions()}
    <button type="button" class="btn primary" onclick={() => records.open('new')}><Plus size={15} />New connection</button>
  {/snippet}
  <div class="page-body">
    <div class="toolbar">
      <input type="search" placeholder="Search name, type or tag" aria-label="Search connections" bind:value={search} />
      <select aria-label="Tag" bind:value={tag}>
        <option value="">All tags</option>
        {#each tags as t (t)}<option value={t}>{t}</option>{/each}
      </select>
      <span class="spacer"></span>
      <span class="muted"><span class="num">{visible.length}</span> of <span class="num">{connections.length}</span></span>
    </div>
    <div class="table-wrap">
      <table class="data">
        <thead>
          <tr>
            <th aria-sort={sort.aria('name')}><SortButton {sort} key="name" label="Name" /></th><th aria-sort={sort.aria('type')}>
              <SortButton {sort} key="type" label="Type" />
            </th><th class="secondary" aria-sort={sort.aria('tags')}><SortButton {sort} key="tags" label="Tags" /></th><th
              aria-sort={sort.aria('tested')}
            >
              <SortButton {sort} key="tested" label="Last test" />
            </th><th aria-sort={sort.aria('status')}><SortButton {sort} key="status" label="Status" /></th><th>
              <span class="sr">Actions</span>
            </th>
          </tr>
        </thead>
        <tbody>
          {#each sorted as c (c.id)}
            {const ok = $derived(c.lastTestResult?.startsWith('Success'))}
            <tr
              class="clickable"
              onclick={(e) => {
                if (!(e.target as Element).closest('button')) records.open(c.id);
              }}
            >
              <td class="strong">{c.name}</td>
              <td>{TYPES[c.type] ?? c.type}</td>
              <td class="secondary">
                {#each (c.tags ?? '')
                  .split(',')
                  .map((t: string) => t.trim())
                  .filter(Boolean) as t, i (i)}
                  <button type="button" class="link tag" onclick={() => (tag = t)}>{t}</button>
                {/each}
              </td>
              <td>
                {#if c.lastTestedAt}
                  <span {@attach tooltip(() => c.lastTestResult ?? formatDateTime(c.lastTestedAt))}>
                    <StatusMark kind={ok ? 'ok' : 'err'} label={`${ok ? 'Passed' : 'Failed'} ${formatRelative(c.lastTestedAt)}`} />
                  </span>
                {:else}<span class="muted">Never tested</span>{/if}
              </td>
              <td><StatusMark kind={c.isActive ? 'on' : 'off'} label={c.isActive ? 'On' : 'Off'} /></td>
              <td class="actions">
                <button
                  type="button"
                  class="btn ghost icon"
                  aria-label="Edit {c.name}"
                  {@attach tooltip(() => 'Edit')}
                  onclick={() => records.open(c.id)}
                >
                  <Pencil size={15} />
                </button>
                <button
                  type="button"
                  class="btn ghost icon danger"
                  aria-label="Delete {c.name}"
                  {@attach tooltip(() => 'Delete')}
                  onclick={() => remove(c)}
                >
                  <Trash2 size={15} />
                </button>
              </td>
            </tr>
          {:else}
            <tr>
              <td colspan="6" class="empty">
                {#if failed}<RetryLoad what="connections" onretry={load} />
                {:else if !loaded}Loading connections
                {:else if connections.length === 0}
                  <div class="empty-state">
                    <StrokeBackground subtle />
                    <h2>No connections</h2>
                    <p>A connection stores the address and sign-in of a database or message queue.</p>
                    <button type="button" class="btn primary" onclick={() => records.open('new')}>New connection</button>
                  </div>
                {:else}No connection matches the search.{/if}
              </td>
            </tr>
          {/each}
        </tbody>
      </table>
    </div>
  </div>
</Page>

{#if form}
  <Sheet title={form.id ? form.name || 'Connection' : 'New connection'} onclose={close}>
    <form id="connection-form" class="fields" onsubmit={save}>
      <div class="field">
        <label for="c-name">Name</label><input id="c-name" bind:value={form.name} autocomplete="off" aria-invalid={invalid('Name')} />
      </div>
      <div class="field">
        <label for="c-type">Type</label>
        <select
          id="c-type"
          bind:value={form.type}
          onchange={() => {
            if (form) Object.assign(form, { token: '', connectionString: '', url: '', table: '' });
          }}
        >
          {#each Object.entries(TYPES) as [value, label] (value)}<option {value}>{label}</option>{/each}
        </select>
      </div>
      {#if usesRecords(form.type)}
        {#if form.id}
          <span class="muted">Leave all three fields blank to keep the saved connection.</span>
        {/if}
        <div class="field">
          <label for="c-url">Server URL</label>
          <input
            id="c-url"
            autocomplete="off"
            spellcheck="false"
            placeholder={form.type === 'Baseport' ? 'http://localhost:5000' : 'http://localhost:4000'}
            bind:value={form.url}
          />
        </div>
        <div class="field">
          <label for="c-table">Table API name</label>
          <input
            id="c-table"
            autocomplete="off"
            spellcheck="false"
            placeholder="orders"
            bind:value={form.table}
            {@attach tooltip(
              () => 'Query steps fetch this table and run SQL locally. Use SELECT * FROM records. Write steps support insert and append.',
            )}
          />
        </div>
        <div class="field">
          <div class="label-row">
            <label for="c-token">{form.type === 'Baseport' ? 'API token' : 'Bearer token'}</label>
            <SecretSelect onpick={(reference) => (form!.token = reference)} />
          </div>
          <input
            id="c-token"
            type="password"
            autocomplete="new-password"
            placeholder={form.type === 'TrailBase' ? 'Optional for public records' : 'Paste the token'}
            bind:value={form.token}
          />
        </div>
      {:else}
        <div class="field">
          <div class="label-row">
            <label for="c-string">Connection string</label>
            {#if !form.id}<button type="button" class="link small" onclick={() => (form!.connectionString = EXAMPLES[form!.type])}>
                Insert example
              </button>{/if}
            {#if form.type !== 'Sqlite'}
              <SecretSelect
                onpick={(reference) =>
                  (form!.connectionString = insertSecret(form!.connectionString, reference, stringBox?.selectionStart))}
              />
            {/if}
          </div>
          <textarea
            id="c-string"
            bind:this={stringBox}
            rows="4"
            spellcheck="false"
            autocomplete="off"
            placeholder={form.id ? 'Saved and encrypted. Type a new connection string to replace it.' : ''}
            aria-invalid={invalid('ConnectionString')}
            bind:value={form.connectionString}></textarea>
        </div>
      {/if}
      <div class="field">
        <label for="c-tags">Tags</label><input
          id="c-tags"
          placeholder="production, erp"
          bind:value={form.tags}
          {@attach tooltip(() => 'Comma-separated')}
        />
      </div>
    </form>
    {#snippet footer()}
      {#if form?.id}
        <button type="button" class="btn danger" onclick={() => remove({ id: form!.id!, name: form!.name })}>Delete</button>
        <button type="button" class="btn" onclick={toggle}>{form.isActive ? 'Turn off' : 'Turn on'}</button>
      {/if}
      <span class="grow"></span>
      <button type="button" class="btn" aria-busy={busy === 'test'} onclick={() => test(form!)}>Test connection</button>
      <button type="submit" form="connection-form" class="btn primary" aria-busy={busy === 'save'}>Save</button>
    {/snippet}
  </Sheet>
{/if}

<style>
  .strong {
    font-weight: 500;
  }
  .tag {
    margin-right: 8px;
    font-size: 12px;
    text-decoration: none;
  }
  .small {
    font-size: 12px;
    font-weight: 400;
  }
  .grow {
    flex: 1;
  }
</style>
