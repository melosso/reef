<script lang="ts">
  import { STORED_HINT } from '../../lib/storedSecret';
  import { unsavedChanges } from '../../lib/unsavedChanges.svelte';
  import { Copy } from '@lucide/svelte';
  import { api } from '../../lib/api';
  import type { OidcSettings } from '../../models/OidcSettings';
  import { fieldErrors } from '../../lib/fieldErrors.svelte';
  import { copyText, notify } from '../../lib/notify';
  import RetryLoad from '../RetryLoad.svelte';
  import { tooltip } from '../../lib/tooltip';

  const redirectUri = `${location.origin}/api/auth/oidc/callback`;
  let form = $state<OidcSettings | null>(null);
  const changes = unsavedChanges(() => form);
  let hasSecret = $state(false);
  let busy = $state(false);
  let failed = $state(false);
  const problems = fieldErrors();

  async function load() {
    const d = await api.get<Partial<OidcSettings>>('/api/admin/oidc-settings').catch((e) => {
      notify.fail(e);
      failed = true;
      return null;
    });
    if (failed && !d) return;
    failed = false;
    hasSecret = !!d?.hasClientSecret;
    form = {
      isEnabled: false,
      name: 'OIDC',
      authority: '',
      clientId: '',
      scopes: 'openid profile email',
      usernameClaim: 'preferred_username',
      emailClaim: 'email',
      createAccounts: false,
      ...(d ?? {}),
      clientSecret: '',
    };
    changes.markSaved();
  }

  $effect(() => {
    load();
  });

  async function save(e: SubmitEvent) {
    e.preventDefault();
    problems.clear();
    busy = true;
    try {
      const submitted = { ...form, clientSecret: '' };
      const body = { ...form };
      if (!body.clientSecret) delete body.clientSecret;
      await api.put('/api/admin/oidc-settings', body);
      if (body.clientSecret) hasSecret = true;
      if (form && form.clientSecret === body.clientSecret) form.clientSecret = '';
      changes.markSaved(JSON.stringify(submitted));
      notify.success('OIDC settings saved', { key: 'oidc-save' });
    } catch (err) {
      problems.read(err);
      notify.fail(err, 'oidc-save');
    } finally {
      busy = false;
    }
  }
</script>

{#if failed}
  <RetryLoad what="OIDC settings" onretry={load} />
{:else if form}
  <form class="fields narrow" onsubmit={save}>
    <p class="muted">
      Reef supports one OpenID Connect provider, for example Pocket ID or Microsoft Entra ID. Sign-in matches accounts by username or
      verified email address.
    </p>
    <label class="check"><input type="checkbox" role="switch" bind:checked={form.isEnabled} />OIDC sign-in enabled</label>
    <div class="field">
      <label for="o-name" {@attach tooltip(() => 'Displayed on the sign-in button')}>Provider name</label><input
        id="o-name"
        placeholder="Pocket ID"
        bind:value={form.name}
        aria-invalid={problems.invalid('Name')}
      />
    </div>
    <div class="field">
      <label for="o-auth">Issuer URL</label><input
        id="o-auth"
        type="url"
        placeholder="https://idp.example.com"
        bind:value={form.authority}
        aria-invalid={problems.invalid('Authority')}
      />
    </div>
    <div class="field">
      <label for="o-redirect" {@attach tooltip(() => 'Register this URL at the provider')}>Redirect URL</label>
      <div class="inline">
        <input id="o-redirect" readonly value={redirectUri} /><button
          type="button"
          class="btn ghost icon"
          aria-label="Copy redirect URL"
          onclick={() => copyText(redirectUri)}
        >
          <Copy size={14} />
        </button>
      </div>
    </div>
    <div class="grid2">
      <div class="field">
        <label for="o-client">Client ID</label><input
          id="o-client"
          bind:value={form.clientId}
          aria-invalid={problems.invalid('ClientId')}
          autocomplete="off"
        />
      </div>
      <div class="field">
        <label for="o-secret">Client secret</label><input
          id="o-secret"
          type="password"
          autocomplete="new-password"
          placeholder={hasSecret ? STORED_HINT : 'Empty for a public client'}
          bind:value={form.clientSecret}
        />
      </div>
    </div>
    <div class="field">
      <label for="o-scopes">Scopes</label><input id="o-scopes" bind:value={form.scopes} aria-invalid={problems.invalid('Scopes')} />
    </div>
    <div class="grid2">
      <div class="field"><label for="o-user">Username claim</label><input id="o-user" bind:value={form.usernameClaim} /></div>
      <div class="field"><label for="o-email">Email claim</label><input id="o-email" bind:value={form.emailClaim} /></div>
    </div>
    <label class="check" {@attach tooltip(() => 'Create a User account for OIDC identities without a matching Reef account')}>
      <input type="checkbox" role="switch" bind:checked={form.createAccounts} />Create accounts on first sign-in
    </label>
    <div><button type="submit" class="btn primary" aria-busy={busy}>Save settings</button></div>
  </form>
{/if}

<style>
  .narrow {
    max-width: 640px;
  }
  .inline {
    display: flex;
    gap: 6px;
  }
</style>
