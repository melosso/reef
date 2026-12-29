<script lang="ts">
  import { onMount } from 'svelte';
  import Page from '../components/Page.svelte';
  import RetryLoad from '../components/RetryLoad.svelte';
  import PasswordSetting from '../components/account/PasswordSetting.svelte';
  import TwoFactorSettings from '../components/account/TwoFactorSettings.svelte';
  import { api } from '../lib/api';
  import { fieldErrors } from '../lib/fieldErrors.svelte';
  import { notify } from '../lib/notify';
  import { match, route } from '../lib/router.svelte';
  import { session } from '../lib/session.svelte';
  import { setTheme, theme, type ThemeChoice } from '../lib/theme.svelte';
  import type { AccountProfile } from '../models/AccountProfile';
  import type { CheckResult } from '../models/CheckResult';

  let profile = $state<AccountProfile | null>(null);
  let displayName = $state('');
  let email = $state('');
  let busy = $state(false);

  const dirty = $derived(!!profile && (displayName !== (profile.displayName ?? '') || email !== (profile.email ?? '')));

  let failed = $state(false);
  const problems = fieldErrors();

  async function load() {
    failed = false;
    try {
      profile = await api.get<AccountProfile>('/api/account/profile');
      displayName = profile.displayName ?? '';
      email = profile.email ?? '';
    } catch (e) {
      failed = true;
      notify.fail(e, 'account-profile');
    }
  }

  onMount(load);

  async function save(e: SubmitEvent) {
    e.preventDefault();
    if (!profile) return;
    problems.clear();
    busy = true;
    try {
      displayName = displayName.trim();
      email = email.trim();
      await api.put<CheckResult>('/api/account/profile', { displayName, email });
      profile = { ...profile, displayName, email };
      session.displayName = displayName || null;
      try {
        localStorage.setItem('reef_display_name', displayName);
      } catch {}
      notify.success('Profile saved', { key: 'account-profile' });
    } catch (error) {
      problems.read(error);
      notify.fail(error, 'account-profile');
    } finally {
      busy = false;
    }
  }
</script>

<Page crumbs={[{ label: 'Profile & preferences' }]} narrow>
  <div class="page-body account">
    {#if profile}
      <section>
        <h2>Basic information</h2>
        <form class="panel settings" onsubmit={save}>
          <div class="setting">
            <span class="name">Username</span>
            <span>{profile.username}</span>
          </div>
          <div class="setting">
            <label class="name" for="a-display">Display name</label>
            <input id="a-display" bind:value={displayName} autocomplete="name" />
          </div>
          <div class="setting">
            <label class="name" for="a-email">Email</label>
            <input id="a-email" type="email" bind:value={email} autocomplete="email" aria-invalid={problems.invalid('Email')} />
          </div>
          <div class="setting">
            <span class="name">Role</span>
            <span>{profile.role}</span>
          </div>
          <div class="setting end">
            <button type="submit" class="btn primary" aria-busy={busy} disabled={!dirty || busy}>Save</button>
          </div>
        </form>
      </section>
      <section>
        <h2>Security</h2>
        <div class="panel settings"><PasswordSetting start={match('/account/:tab', route.path)?.tab === 'password'} /></div>
      </section>
      <TwoFactorSettings bind:profile />
    {:else if failed}<RetryLoad what="profile" onretry={load} />{/if}
    <section>
      <h2>Personalization</h2>
      <div class="panel settings">
        <div class="setting">
          <label class="name" for="a-theme">Theme</label>
          <select id="a-theme" value={theme.choice} onchange={(e) => setTheme(e.currentTarget.value as ThemeChoice)}>
            <option value="system">System default</option>
            <option value="light">Light</option>
            <option value="dark">Dark</option>
          </select>
        </div>
      </div>
    </section>
  </div>
</Page>

<style>
  .account {
    gap: 28px;
  }
  .account :global(h2) {
    margin-bottom: 10px;
  }
  .account :global(.settings) {
    padding: 0 16px;
  }
  .account :global(.settings > * + .setting) {
    border-top: 1px solid var(--line);
  }
  .account :global(.setting) {
    display: flex;
    align-items: center;
    gap: 12px;
    min-height: 56px;
    padding: 10px 0;
  }
  .account :global(.setting .name) {
    flex: 1;
    margin: 0;
    font-size: 14px;
    font-weight: 500;
    color: var(--ink);
  }
  .account :global(.setting .name p) {
    margin: 2px 0 0;
    font-size: 12px;
    font-weight: 400;
  }
  .account :global(.setting :is(input, select)) {
    width: 320px;
    max-width: 50%;
  }
  .account :global(.settings > :is(form, .setup)) {
    max-width: 480px;
    padding-bottom: 16px;
  }
  .end {
    justify-content: flex-end;
  }
</style>
