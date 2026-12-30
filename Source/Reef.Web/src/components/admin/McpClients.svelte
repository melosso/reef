<script lang="ts">
  import RetryLoad from '../RetryLoad.svelte';
  import { Pencil, Plus, Trash2 } from '@lucide/svelte';
  import CreatedKey from './CreatedKey.svelte';
  import { api } from '../../lib/api';
  import { confirm } from '../../lib/confirm.svelte';
  import { formatDateTime } from '../../lib/format';
  import { notify } from '../../lib/notify';
  import { tooltip } from '../../lib/tooltip';
  import { unsavedChanges } from '../../lib/unsavedChanges.svelte';
  import type { ApiKeyCreated } from '../../models/ApiKeyCreated';
  import type { McpClient } from '../../models/McpClient';

  const examples = ['Claude Code', 'Codex', 'OpenCode', 'Gemini CLI', 'Antigravity CLI', 'Cursor', 'Mistral Vibe'];

  let clients = $state<McpClient[]>([]);
  let dialog: HTMLDialogElement;
  let name = $state('');
  let example = $state('');
  let canRun = $state(false);
  let canChange = $state(false);
  let editing = $state<McpClient | null>(null);
  let created = $state('');
  let busy = $state(false);
  const changes = unsavedChanges(() => [name, canRun, canChange]);

  let loaded = $state(false);
  let failed = $state(false);

  async function load() {
    try {
      clients = await api.get<McpClient[]>('/api/admin/mcp/clients');
      loaded = true;
      failed = false;
    } catch (e) {
      failed = !loaded;
      notify.fail(e, 'mcp-clients');
    }
  }

  $effect(() => {
    load();
  });

  const access = (c: McpClient) =>
    [c.canRun && 'Run workflows', c.canChange && 'Change workflows'].filter(Boolean).join(', ') || 'Read-only';

  function open(client: McpClient | null = null) {
    editing = client;
    name = client?.name ?? '';
    example = examples[Math.floor(Math.random() * examples.length)];
    canRun = client?.canRun ?? false;
    canChange = client?.canChange ?? false;
    created = '';
    changes.markSaved();
    dialog.showModal();
  }

  async function cancel() {
    if (await changes.canDiscard()) dialog.close();
  }

  async function save(e: SubmitEvent) {
    e.preventDefault();
    busy = true;
    try {
      if (editing) {
        await api.put(`/api/admin/mcp/clients/${editing.id}`, { canRun, canChange });
        notify.success(`${editing.name} updated`);
        dialog.close();
        await load();
        return;
      }
      const level = canRun ? (canChange ? 'write' : 'run') : canChange ? 'change' : 'read';
      const key = await api.post<ApiKeyCreated>('/api/admin/api-keys', {
        name: name.trim(),
        permissions: JSON.stringify({ mcp: level }),
      });
      created = key.apiKey;
      changes.markSaved();
      await load();
    } catch (err) {
      notify.fail(err, 'mcp-client-save');
    } finally {
      busy = false;
    }
  }

  async function remove(client: McpClient) {
    if (
      !(await confirm({
        title: `Revoke ${client.name}?`,
        message: 'Requests with this key fail after revocation.',
        confirm: 'Revoke key',
        danger: true,
      }))
    )
      return;
    try {
      await api.del(`/api/admin/api-keys/${client.id}`);
      notify.success(`${client.name} revoked`);
      await load();
    } catch (e) {
      notify.fail(e);
    }
  }
</script>

<div class="toolbar">
  <h2>Clients</h2>
  <span class="spacer"></span>
  <button type="button" class="btn" onclick={() => open()}><Plus size={15} />New client</button>
</div>
<div class="table-wrap">
  <table class="data">
    <thead>
      <tr><th>Name</th><th>Last used</th><th><span class="sr">Actions</span></th></tr>
    </thead>
    <tbody>
      {#each clients as client (client.id)}
        <tr>
          <td class="strong"><span {@attach tooltip(() => access(client))}>{client.name}</span></td>
          <td>{client.lastUsedAt ? formatDateTime(client.lastUsedAt) : 'Never'}</td>
          <td class="actions">
            <button
              type="button"
              class="btn ghost icon"
              aria-label="Edit {client.name}"
              {@attach tooltip(() => 'Edit')}
              onclick={() => open(client)}
            >
              <Pencil size={15} />
            </button>
            <button
              type="button"
              class="btn ghost icon danger"
              aria-label="Revoke {client.name}"
              {@attach tooltip(() => 'Revoke')}
              onclick={() => remove(client)}
            >
              <Trash2 size={15} />
            </button>
          </td>
        </tr>
      {:else}
        <tr>
          <td colspan="3" class="empty">
            {#if failed}<RetryLoad what="clients" onretry={load} />
            {:else if !loaded}Loading clients
            {:else}No clients{/if}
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
  aria-labelledby="client-title"
>
  {#if created}
    <CreatedKey id="client-title" title="Client created" value={created} ondone={() => dialog.close()} />
  {:else}
    <form onsubmit={save}>
      <div class="dbody fields">
        <h2 id="client-title">{editing ? `Edit ${editing.name}` : 'New client'}</h2>
        {#if !editing}
          <div class="field">
            <label for="m-name">Name</label><input id="m-name" bind:value={name} placeholder={example} autocomplete="off" />
          </div>
        {/if}
        <label class="check"><input type="checkbox" role="switch" bind:checked={canRun} />Run workflows</label>
        <label class="check"><input type="checkbox" role="switch" bind:checked={canChange} />Change workflows</label>
      </div>
      <div class="dfoot">
        <button type="button" class="btn" onclick={cancel}>Cancel</button>
        <button type="submit" class="btn primary" aria-busy={busy}>{editing ? 'Save' : 'Create key'}</button>
      </div>
    </form>
  {/if}
</dialog>

<style>
  h2 {
    font-size: 14px;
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
