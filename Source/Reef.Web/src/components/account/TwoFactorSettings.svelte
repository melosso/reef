<script lang="ts">
  import { api } from '../../lib/api';
  import { copyText, notify } from '../../lib/notify';
  import { tooltip } from '../../lib/tooltip';
  import type { AccountProfile } from '../../models/AccountProfile';
  import type { CheckResult } from '../../models/CheckResult';
  import type { TotpConfirmResult } from '../../models/TotpConfirmResult';
  import type { TotpSetup } from '../../models/TotpSetup';
  import StatusMark from '../StatusMark.svelte';

  let { profile = $bindable() }: { profile: AccountProfile } = $props();

  let busy = $state<string | null>(null);
  let totp = $state<{ qr: string; key: string } | null>(null);
  let reconfirm = $state(false);
  let reconfirmCode = $state('');
  let verifyCode = $state('');
  let turningOff = $state(false);
  let password = $state('');
  let backupCodes = $state<string[]>([]);

  const totpActive = $derived(!!profile.mfaEnabled && profile.mfaMethod === 'totp');
  const emailActive = $derived(!!profile.mfaEnabled && profile.mfaMethod === 'email');

  async function step(name: string, fn: () => Promise<void>) {
    busy = name;
    try {
      await fn();
    } catch (e) {
      notify.fail(e, `account-${name}`);
    } finally {
      busy = null;
    }
  }

  function showSetup(data: TotpSetup) {
    totp = { qr: data.qrCodePng, key: data.secretBase32.match(/.{1,4}/g)?.join(' ') ?? data.secretBase32 };
    verifyCode = '';
  }

  const startTotp = () => step('totp', async () => showSetup(await api.post<TotpSetup>('/api/account/mfa/totp/setup', {})));

  const submitReconfirm = (e: SubmitEvent) => {
    e.preventDefault();
    return step('reconfirm', async () => {
      showSetup(await api.post<TotpSetup>('/api/account/mfa/totp/setup', { currentCode: reconfirmCode.replace(/\s/g, '') }));
      reconfirm = false;
      reconfirmCode = '';
    });
  };

  const confirmTotp = (e: SubmitEvent) => {
    e.preventDefault();
    return step('verify', async () => {
      const data = await api.post<TotpConfirmResult>('/api/account/mfa/totp/confirm', { code: verifyCode.replace(/\s/g, '') });
      totp = null;
      profile = { ...profile, mfaEnabled: true, mfaMethod: 'totp' };
      notify.success('Authenticator app is active');
      backupCodes = data.backupCodes ?? [];
    });
  };

  function downloadBackupCodes() {
    const lines = [
      '# Reef two-factor authentication backup codes',
      `# Account: ${profile.username}`,
      `# Generated: ${new Date().toISOString().split('T')[0]}`,
      '# Each code works once.',
      '',
      'backup_codes:',
      ...backupCodes.map((c) => `  - ${c}`),
    ];
    const a = document.createElement('a');
    a.href = URL.createObjectURL(new Blob([lines.join('\n')], { type: 'text/yaml' }));
    a.download = `reef-backup-codes-${profile.username}.yaml`;
    a.click();
    URL.revokeObjectURL(a.href);
  }

  const enableEmail = () =>
    step('email', async () => {
      await api.post<CheckResult>('/api/account/mfa/email/enable');
      profile = { ...profile, mfaEnabled: true, mfaMethod: 'email' };
      notify.success('Email codes are active');
    });

  function stopTurningOff() {
    turningOff = false;
    password = '';
  }

  const disableMfa = (e: SubmitEvent) => {
    e.preventDefault();
    return step('disable', async () => {
      await api.post<CheckResult>('/api/account/mfa/disable', { password });
      stopTurningOff();
      profile = { ...profile, mfaEnabled: false, mfaMethod: null };
      notify.success('Two-factor authentication is off');
    });
  };

  function autofocus(input: HTMLInputElement) {
    input.focus();
  }

  const emailHint = $derived(
    emailActive
      ? `Codes are sent to ${profile.email || 'your email address'}`
      : totpActive
        ? 'Disable the authenticator app to use email codes'
        : !profile.emailMfaAvailable
          ? 'This server did not configure this setting'
          : !profile.email
            ? 'Save an email address first'
            : `Codes are sent to ${profile.email}`,
  );
</script>

{#snippet offForm()}
  <form class="fields" onsubmit={disableMfa}>
    <div class="field">
      <label for="a-off">Current password</label>
      <input id="a-off" type="password" autocomplete="current-password" {@attach autofocus} bind:value={password} />
    </div>
    <div class="row">
      <button type="submit" class="btn danger" aria-busy={busy === 'disable'} disabled={busy === 'disable'}>Disable</button>
      <button type="button" class="btn" onclick={stopTurningOff}>Cancel</button>
    </div>
  </form>
{/snippet}

<section>
  <h2>Two-factor authentication</h2>
  <div class="panel settings">
    <div class="setting">
      <div class="name">
        <span {@attach tooltip(() => 'Codes from an app such as Aegis, 1Password or Google Authenticator')}>Authenticator app</span>
      </div>
      {#if totpActive}<StatusMark kind="on" label="Active" />{/if}
      {#if !totp && !reconfirm && !(totpActive && turningOff)}
        <button
          type="button"
          class="btn"
          disabled={emailActive}
          aria-busy={busy === 'totp'}
          onclick={() => (totpActive ? (reconfirm = true) : startTotp())}
        >
          {totpActive ? 'Reconfigure' : 'Set up'}
        </button>
        {#if totpActive}<button type="button" class="btn danger" onclick={() => (turningOff = true)}>Disable</button>{/if}
      {/if}
    </div>
    {#if backupCodes.length}
      <div class="fields backup">
        <p>Backup codes. Each code signs you in once without the app. The codes are displayed once.</p>
        <ul>
          {#each backupCodes as code (code)}<li class="num">{code}</li>{/each}
        </ul>
        <div class="row">
          <button type="button" class="btn" onclick={() => copyText(backupCodes.join('\n'))}>Copy</button>
          <button type="button" class="btn" onclick={downloadBackupCodes}>Download</button>
          <button type="button" class="btn primary" onclick={() => (backupCodes = [])}>Done</button>
        </div>
      </div>
    {/if}
    {#if totp}
      <div class="setup">
        <img src="data:image/png;base64,{totp.qr}" alt="QR code for the authenticator app" width="160" height="160" />
        <div class="fields">
          <div>
            <span class="muted">Manual key</span>
            <div class="key">{totp.key}</div>
          </div>
          <form class="fields" onsubmit={confirmTotp}>
            <div class="field">
              <label for="a-verify">Code from the app</label><input
                id="a-verify"
                class="number"
                inputmode="numeric"
                autocomplete="one-time-code"
                bind:value={verifyCode}
              />
            </div>
            <div class="row">
              <button type="submit" class="btn primary" aria-busy={busy === 'verify'}>Activate</button><button
                type="button"
                class="btn"
                onclick={() => (totp = null)}
              >
                Cancel
              </button>
            </div>
          </form>
        </div>
      </div>
    {:else if reconfirm}
      <form class="fields" onsubmit={submitReconfirm}>
        <div class="field">
          <label for="a-reconfirm">Code from the current app</label><input
            id="a-reconfirm"
            class="number"
            inputmode="numeric"
            autocomplete="one-time-code"
            bind:value={reconfirmCode}
          />
        </div>
        <div class="row">
          <button type="submit" class="btn primary" aria-busy={busy === 'reconfirm'}>Continue</button><button
            type="button"
            class="btn"
            onclick={() => (reconfirm = false)}
          >
            Cancel
          </button>
        </div>
      </form>
    {:else if totpActive && turningOff}
      {@render offForm()}
    {/if}
    <div class="setting">
      <div class="name">
        Email codes
        <p class="muted">{emailHint}</p>
      </div>
      {#if emailActive}
        <StatusMark kind="on" label="Active" />
        {#if !turningOff}<button type="button" class="btn danger" onclick={() => (turningOff = true)}>Disable</button>{/if}
      {:else}
        <button
          type="button"
          class="btn"
          aria-busy={busy === 'email'}
          disabled={totpActive || !profile.emailMfaAvailable || !profile.email}
          onclick={enableEmail}
        >
          Enable
        </button>
      {/if}
    </div>
    {#if emailActive && turningOff}{@render offForm()}{/if}
  </div>
</section>

<style>
  .backup {
    padding: 16px;
  }
  .backup ul {
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(120px, 1fr));
    gap: 6px 16px;
    margin: 0;
    padding: 0;
    list-style: none;
  }
  .row {
    display: flex;
    gap: 8px;
  }
  .setup {
    display: flex;
    gap: 20px;
    align-items: flex-start;
  }
  .setup img {
    border: 1px solid var(--line);
    border-radius: var(--radius);
    background: #ffffff;
  }
  .key {
    font-size: 14px;
    margin-top: 4px;
    word-break: break-all;
  }
</style>
