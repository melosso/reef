<script lang="ts">
  import { onMount } from 'svelte';
  import { api } from '../lib/api';
  import type { PasswordChangeResult } from '../models/PasswordChangeResult';
  import { tooltip } from '../lib/tooltip';
  import type { TokenValidation } from '../models/TokenValidation';
  import { fieldErrors } from '../lib/fieldErrors.svelte';
  import { notify } from '../lib/notify';
  import { navigate } from '../lib/router.svelte';
  import { session } from '../lib/session.svelte';

  let dialog: HTMLDialogElement;
  let current = $state('');
  let next = $state('');
  let busy = $state(false);
  const problems = fieldErrors();

  onMount(async () => {
    const data = await api.post<TokenValidation>('/api/auth/validate', { token: session.token }).catch(() => null);
    if (data?.valid && data.passwordChangeRequired) dialog.showModal();
  });

  async function submit(e: SubmitEvent) {
    e.preventDefault();
    problems.clear();
    busy = true;
    try {
      const data = await api.post<PasswordChangeResult>('/api/auth/change-password', { currentPassword: current, newPassword: next });
      notify.success('Password changed');
      dialog.close();
      if (data?.requiresLogoff) navigate('/logout');
    } catch (error) {
      problems.read(error);
      notify.fail(error, 'password-required');
    } finally {
      busy = false;
    }
  }
</script>

<dialog bind:this={dialog} closedby="none" oncancel={(e) => e.preventDefault()} aria-labelledby="pw-title">
  <form onsubmit={submit}>
    <div class="body fields">
      <h2 id="pw-title">Change your password</h2>
      <p class="muted">An administrator requires a new password for this account.</p>
      <div class="field">
        <label for="pw-current">Current password</label><input
          id="pw-current"
          type="password"
          autocomplete="current-password"
          bind:value={current}
          aria-invalid={problems.invalid('CurrentPassword')}
        />
      </div>
      <div class="field">
        <label for="pw-new">New password</label><input
          id="pw-new"
          type="password"
          autocomplete="new-password"
          bind:value={next}
          aria-invalid={problems.invalid('NewPassword')}
          {@attach tooltip(() => 'At least 6 characters, different from the current password')}
        />
      </div>
    </div>
    <div class="foot">
      <a class="btn" href="/logout">Sign out</a><button type="submit" class="btn primary" aria-busy={busy} disabled={busy}>
        Change password
      </button>
    </div>
  </form>
</dialog>

<style>
  .body {
    padding: 20px;
    min-width: 380px;
  }
  .foot {
    display: flex;
    justify-content: flex-end;
    gap: 8px;
    padding: 12px 20px;
    border-top: 1px solid var(--line);
  }
</style>
