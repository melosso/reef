<script lang="ts">
  import RetryLoad from '../RetryLoad.svelte';
  import { unsavedChanges } from '../../lib/unsavedChanges.svelte';
  import { Pencil, Plus, Trash2 } from '@lucide/svelte';
  import Sheet from '../Sheet.svelte';
  import SortButton from '../SortButton.svelte';
  import { sorting } from '../../lib/sorting.svelte';
  import StatusMark from '../StatusMark.svelte';
  import { api } from '../../lib/api';
  import type { User } from '../../models/User';
  import { confirm } from '../../lib/confirm.svelte';
  import { formatDateTime, formatRelative } from '../../lib/format';
  import { fieldErrors } from '../../lib/fieldErrors.svelte';
  import { notify } from '../../lib/notify';
  import { session } from '../../lib/session.svelte';
  import { tooltip } from '../../lib/tooltip';

  interface Form {
    id?: string;
    isFirstAdmin?: boolean;
    username: string;
    newUsername: string;
    displayName: string;
    password: string;
    role: string;
    isActive: boolean;
  }

  let users = $state<User[]>([]);
  let form = $state<Form | null>(null);
  const changes = unsavedChanges(() => form);
  let busy = $state(false);
  const problems = fieldErrors();

  let loaded = $state(false);
  let failed = $state(false);

  async function load() {
    try {
      users = await api.get<User[]>('/api/admin/users');
      loaded = true;
      failed = false;
    } catch (e) {
      failed = !loaded;
      notify.fail(e, 'users');
    }
  }

  $effect(() => {
    load();
  });

  function create() {
    problems.clear();
    form = { username: '', newUsername: '', displayName: '', password: '', role: 'User', isActive: true };
    changes.markSaved();
  }

  async function close() {
    if (await changes.canDiscard()) form = null;
  }

  function edit(u: User) {
    problems.clear();
    form = {
      id: u.id,
      isFirstAdmin: u.isFirstAdmin,
      username: u.username,
      newUsername: u.username,
      displayName: u.displayName ?? '',
      password: '',
      role: u.role,
      isActive: u.isActive,
    };
    changes.markSaved();
  }

  async function save(e: SubmitEvent) {
    e.preventDefault();
    if (!form) return;
    problems.clear();
    busy = true;
    try {
      if (!form.id) {
        await api.post('/api/admin/users', { username: form.username.trim(), password: form.password, role: form.role });
      } else {
        if (form.newUsername.trim() && form.newUsername.trim() !== form.username) {
          await api.put(`/api/admin/users/${form.id}/username`, { newUsername: form.newUsername.trim() });
        }
        await api.put(`/api/admin/users/${form.id}`, {
          role: form.role,
          isActive: form.isActive,
          displayName: form.displayName.trim() || null,
          ...(form.password ? { password: form.password } : {}),
        });
      }
      notify.success(`${form.newUsername || form.username} saved`, { key: 'user-save' });
      form = null;
      await load();
    } catch (err) {
      problems.read(err);
      notify.fail(err, 'user-save');
    } finally {
      busy = false;
    }
  }

  async function remove(u: User) {
    if (
      !(await confirm({
        title: `Delete ${u.username}?`,
        message: 'The account loses access. Audit entries keep the username.',
        confirm: 'Delete user',
        danger: true,
      }))
    )
      return;
    try {
      await api.del(`/api/admin/users/${u.id}`);
      notify.success(`${u.username} deleted`);
      await load();
    } catch (e) {
      notify.fail(e);
    }
  }
  const sort = sorting('users');
  const sorted = $derived(
    sort.apply(users, {
      name: (r) => r.username,
      role: (r) => r.role,
      status: (r) => Number(!r.isActive),
      seen: (r) => r.lastLoginAt || r.lastSeenAt,
      created: (r) => r.createdAt,
    }),
  );
</script>

<div class="toolbar">
  <span class="spacer"></span><button type="button" class="btn primary" onclick={create}>
    <Plus size={15} />New user
  </button>
</div>
<div class="table-wrap">
  <table class="data">
    <thead>
      <tr>
        <th aria-sort={sort.aria('name')}><SortButton {sort} key="name" label="Username" /></th><th aria-sort={sort.aria('role')}>
          <SortButton {sort} key="role" label="Role" />
        </th><th aria-sort={sort.aria('status')}><SortButton {sort} key="status" label="Status" /></th><th aria-sort={sort.aria('seen')}>
          <SortButton {sort} key="seen" label="Last seen" />
        </th><th aria-sort={sort.aria('created')}><SortButton {sort} key="created" label="Created" /></th><th>
          <span class="sr">Actions</span>
        </th>
      </tr>
    </thead>
    <tbody>
      {#each sorted as u (u.id)}
        {const seen = $derived(u.lastLoginAt || u.lastSeenAt)}
        <tr>
          <td>
            <span class="who">
              <span class="strong">{u.username}</span>
              {#if u.displayName}<span class="muted">{u.displayName}</span>{/if}
              {#if u.username === session.username}<span class="muted">(you)</span>{/if}
            </span>
          </td>
          <td><span class="role">{u.role}</span></td>
          <td><StatusMark kind={u.isActive ? 'on' : 'off'} label={u.isActive ? 'Active' : 'Off'} /></td>
          <td><span {@attach tooltip(() => formatDateTime(seen))}>{seen ? formatRelative(seen) : 'Never'}</span></td>
          <td>{formatDateTime(u.createdAt)}</td>
          <td class="actions">
            <button
              type="button"
              class="btn ghost icon"
              aria-label="Edit {u.username}"
              {@attach tooltip(() => 'Edit')}
              onclick={() => edit(u)}
            >
              <Pencil size={15} />
            </button>
            {#if !u.isFirstAdmin && u.username !== session.username}<button
                type="button"
                class="btn ghost icon danger"
                aria-label="Delete {u.username}"
                {@attach tooltip(() => 'Delete')}
                onclick={() => remove(u)}
              >
                <Trash2 size={15} />
              </button>{/if}
          </td>
        </tr>
      {:else}
        <tr>
          <td colspan="6" class="empty">
            {#if failed}<RetryLoad what="users" onretry={load} />
            {:else if !loaded}Loading users
            {:else}No users{/if}
          </td>
        </tr>
      {/each}
    </tbody>
  </table>
</div>

{#if form}
  <Sheet title={form.id ? form.username : 'New user'} onclose={close}>
    <form id="user-form" class="fields" onsubmit={save}>
      {#if form.id}
        <div class="field">
          <label for="u-name">Username</label><input
            id="u-name"
            bind:value={form.newUsername}
            autocomplete="off"
            autocapitalize="none"
            aria-invalid={problems.invalid('Username')}
          />
        </div>
        <div class="field"><label for="u-display">Display name</label><input id="u-display" bind:value={form.displayName} /></div>
      {:else}
        <div class="field">
          <label for="u-name">Username</label><input
            id="u-name"
            bind:value={form.username}
            autocomplete="off"
            autocapitalize="none"
            aria-invalid={problems.invalid('Username')}
          />
        </div>
      {/if}
      <div class="field">
        <label
          for="u-role"
          {@attach tooltip(() =>
            form?.isFirstAdmin ? 'The first administrator keeps the Admin role' : 'Admins manage users, API keys and settings',
          )}
        >
          Role
        </label>
        <select id="u-role" bind:value={form.role} disabled={form.isFirstAdmin} aria-invalid={problems.invalid('Role')}>
          <option value="User">User</option><option value="Admin">Admin</option>
        </select>
      </div>
      <div class="field">
        <label for="u-pass" {@attach tooltip(() => (form?.id ? 'Leave empty to keep the current password' : null))}>
          {form.id ? 'New password' : 'Password'}
        </label><input
          id="u-pass"
          type="password"
          autocomplete="new-password"
          bind:value={form.password}
          aria-invalid={problems.invalid('Password')}
        />
      </div>
      {#if form.id}<label class="check"><input type="checkbox" role="switch" bind:checked={form.isActive} />Active account</label>{/if}
    </form>
    {#snippet footer()}
      <button type="button" class="btn" onclick={close}>Cancel</button>
      <button type="submit" form="user-form" class="btn primary" aria-busy={busy}>Save</button>
    {/snippet}
  </Sheet>
{/if}

<style>
  .spacer {
    flex: 1;
  }
  .strong {
    font-weight: 500;
  }
  .role {
    white-space: nowrap;
  }
  .who {
    display: inline-flex;
    flex-wrap: wrap;
    gap: 0 6px;
  }
</style>
