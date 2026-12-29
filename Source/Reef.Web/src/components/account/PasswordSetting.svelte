<script lang="ts">
  import { untrack } from 'svelte';
  import { api } from '../../lib/api';
  import { fieldErrors } from '../../lib/fieldErrors.svelte';
  import { notify } from '../../lib/notify';
  import { navigate } from '../../lib/router.svelte';
  import { tooltip } from '../../lib/tooltip';
  import type { PasswordChangeResult } from '../../models/PasswordChangeResult';

  let { start = false }: { start?: boolean } = $props();

  let open = $state(untrack(() => start));
  let current = $state('');
  let next = $state('');
  let busy = $state(false);
  const problems = fieldErrors();

  function close() {
    open = false;
    current = next = '';
  }

  async function submit(e: SubmitEvent) {
    e.preventDefault();
    problems.clear();
    busy = true;
    try {
      await api.post<PasswordChangeResult>('/api/auth/change-password', { currentPassword: current, newPassword: next });
      notify.success('Password changed. Sign in with the new password.', { key: 'account-password' });
      setTimeout(() => navigate('/logout'), 1500);
    } catch (error) {
      problems.read(error);
      notify.fail(error, 'account-password');
    } finally {
      busy = false;
    }
  }

  function autofocus(input: HTMLInputElement) {
    input.focus();
  }
</script>

<div class="setting">
  <span class="name">Password</span>
  {#if !open}<button type="button" class="btn" onclick={() => (open = true)}>Change password</button>{/if}
</div>
{#if open}
  <form class="fields" onsubmit={submit}>
    <div class="field">
      <label for="a-current">Current password</label>
      <input
        id="a-current"
        type="password"
        autocomplete="current-password"
        {@attach autofocus}
        bind:value={current}
        aria-invalid={problems.invalid('CurrentPassword')}
      />
    </div>
    <div class="field">
      <label for="a-new">New password</label>
      <input
        id="a-new"
        type="password"
        autocomplete="new-password"
        bind:value={next}
        aria-invalid={problems.invalid('NewPassword')}
        {@attach tooltip(() => 'At least 6 characters, different from the current password')}
      />
    </div>
    <div class="row">
      <button type="submit" class="btn primary" aria-busy={busy} disabled={busy} {@attach tooltip(() => 'Signs you out')}>
        Change password
      </button>
      <button type="button" class="btn" onclick={close}>Cancel</button>
    </div>
  </form>
{/if}

<style>
  .row {
    display: flex;
    gap: 8px;
  }
</style>
