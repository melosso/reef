<script lang="ts">
  import type { LoginResult } from '../models/LoginResult';
  import { onMount } from 'svelte';
  import AuthCard from '../components/AuthCard.svelte';
  import CodeInput from '../components/CodeInput.svelte';
  import 'altcha';
  import type {} from 'altcha/types/svelte';
  import type { AltchaWidgetElement } from 'altcha/types/generic';
  import { ApiError, request } from '../lib/api';
  import { navigate, route } from '../lib/router.svelte';
  import { maySignIn, restoreFromCookie, session, storeSession } from '../lib/session.svelte';
  import { notify } from '../lib/notify';
  import { tooltip } from '../lib/tooltip';

  const OIDC_PROBLEMS: Record<string, string> = {
    failed: 'OIDC sign-in failed. Try again.',
    denied: 'OIDC sign-in was cancelled.',
    no_account: 'No account matches this sign-in.',
    disabled: 'OIDC sign-in is turned off.',
  };

  let rememberMe = $state(false);
  let username = $state('');
  let usernameError = $state(false);
  let altcha = $state('');
  let altchaWidget = $state<AltchaWidgetElement>();
  let password = $state('');
  let passwordError = $state(false);
  let code = $state('');
  let busy = $state(false);
  let backup = $state(false);
  let mfa = $state<{ sessionId: string; method: string } | null>(null);
  let oidc = $state<{ enabled: boolean; name: string } | null>(null);

  const next = () => {
    const target = route.query.get('next');
    const page = target?.split('?')[0].toLowerCase();
    return target && target.startsWith('/') && !target.startsWith('//') && !['/', '/index', '/login', '/logout', '/logoff'].includes(page!)
      ? target
      : '/workflows';
  };

  onMount(() => {
    const problem = route.query.get('sso');
    if (problem) notify.error(OIDC_PROBLEMS[problem] ?? OIDC_PROBLEMS.failed);
    const sessionId = route.query.get('mfa');
    if (sessionId) mfa = { sessionId, method: route.query.get('method') ?? '' };
    else if (session.token) navigate(next(), true);
    else if (!problem && maySignIn()) {
      void restoreFromCookie().then((restored) => {
        if (restored && route.path === '/login' && !busy && !mfa) navigate(next(), true);
      });
    }
    fetch('/api/auth/oidc/status')
      .then((r) => r.json())
      .then((d) => (oidc = d))
      .catch(() => {});
  });

  async function signIn(e: SubmitEvent) {
    e.preventDefault();
    busy = true;
    try {
      const data = await request<LoginResult>('POST', '/api/auth/login', { username, password, altcha, rememberMe });
      if (data?.mfaRequired) {
        mfa = { sessionId: data.mfaSessionId ?? '', method: data.mfaMethod ?? '' };
        return;
      }
      storeSession(data);
      navigate(next(), true);
    } catch (error) {
      usernameError = error instanceof ApiError && error.errors.some((x) => x.field === 'Username');
      passwordError = error instanceof ApiError && error.status === 401;
      notify.fail(error, 'sign-in');
      // The server accepts each solution once
      void altchaWidget?.verify();
    } finally {
      busy = false;
    }
  }

  async function verify(e?: SubmitEvent) {
    e?.preventDefault();
    if (!mfa || !code || (!backup && code.length !== 6)) return;
    busy = true;
    try {
      const data = await request<LoginResult>('POST', '/api/auth/mfa', { mfaSessionId: mfa.sessionId, code });
      storeSession(data);
      navigate(next(), true);
    } catch (error) {
      code = '';
      notify.fail(error, 'sign-in');
    } finally {
      busy = false;
    }
  }

  async function resend() {
    if (!mfa) return;
    try {
      await request('POST', '/api/auth/resend-otp', { mfaSessionId: mfa.sessionId });
      notify.success('New code sent to your email address.');
    } catch (error) {
      notify.fail(error);
    }
  }

  $effect(() => {
    if (!backup && code.length === 6) verify();
  });

  function focus(node: HTMLInputElement) {
    node.focus();
  }
</script>

<AuthCard title={mfa ? 'Verification code' : 'Sign in to Reef'}>
  {#if !mfa}
    {#if oidc?.enabled}
      <a class="btn full" href={rememberMe ? '/api/auth/oidc/start?rememberMe=true' : '/api/auth/oidc/start'} rel="nofollow">
        Sign in with {oidc.name}
      </a>
      <div class="or"><span>or</span></div>
    {/if}
    <form onsubmit={signIn} class="fields">
      <div class="field">
        <label for="username" {@attach tooltip(() => 'Email address or username')}>Email</label>
        <input
          id="username"
          bind:value={username}
          aria-invalid={usernameError ? 'true' : undefined}
          oninput={() => (usernameError = false)}
          inputmode="email"
          autocomplete="username"
          autocapitalize="none"
          spellcheck="false"
          {@attach focus}
        />
      </div>
      <div class="field">
        <div class="label-row">
          <label for="password">Password</label>
          <a href="/forgot-password">Forgot password?</a>
        </div>
        <input
          id="password"
          type="password"
          bind:value={password}
          aria-invalid={passwordError ? 'true' : undefined}
          oninput={() => (passwordError = false)}
          autocomplete="current-password"
        />
      </div>
      <label class="check">
        <input type="checkbox" role="switch" bind:checked={rememberMe} disabled={busy} />
        Keep me signed in
      </label>
      {#if window.isSecureContext}
        <altcha-widget
          bind:this={altchaWidget}
          challenge="/api/auth/altcha"
          auto="onload"
          onstatechange={(e) => (altcha = e.detail.state === 'verified' ? (e.detail.payload ?? '') : '')}
        ></altcha-widget>
      {/if}
      <button class="btn primary full" type="submit" aria-busy={busy} disabled={busy}>Sign in</button>
    </form>
  {:else}
    <p class="hint">
      {#if backup}
        Enter one of your backup codes. Each code works once.
      {:else}
        {mfa.method === 'email'
          ? 'Enter the 6-digit code sent to your email address.'
          : 'Enter the 6-digit code from your authenticator app.'}
      {/if}
    </p>
    <form onsubmit={verify} class="fields">
      {#if backup}
        <div class="field">
          <label for="backup-code">Backup code</label>
          <input id="backup-code" bind:value={code} placeholder="A1B2-C3D4" autocomplete="off" spellcheck="false" {@attach focus} />
        </div>
      {:else}
        <CodeInput bind:value={code} />
      {/if}
      <button class="btn primary full" type="submit" aria-busy={busy} disabled={busy || (backup ? !code : code.length !== 6)}>
        Verify
      </button>
    </form>
    <div class="links">
      {#if mfa.method === 'email'}<button type="button" class="link" onclick={resend}>Send a new code</button>
      {:else}
        <button
          type="button"
          class="link"
          onclick={() => {
            code = '';
            backup = !backup;
          }}
        >
          {backup ? 'Use authenticator app' : 'Use a backup code'}
        </button>
      {/if}
      <button
        type="button"
        class="link"
        onclick={() => {
          mfa = null;
          code = '';
          backup = false;
        }}
      >
        Use another account
      </button>
    </div>
  {/if}
</AuthCard>

<style>
  .hint {
    margin: 0;
    font-size: 14px;
    color: var(--soft);
  }
  .or {
    display: flex;
    align-items: center;
    gap: 12px;
    color: var(--muted);
    font-size: 12px;
  }
  .or::before,
  .or::after {
    content: '';
    flex: 1;
    border-top: 1px solid var(--line);
  }
  altcha-widget {
    --altcha-max-width: 100%;
    --altcha-border-radius: var(--radius);
    --altcha-border-color: transparent;
    --altcha-color-base: var(--bg);
    --altcha-color-base-content: var(--soft);
    --altcha-color-primary: var(--accent);
    --altcha-color-primary-content: var(--on-accent);
    --altcha-color-success: var(--ok);
    --altcha-color-error: var(--err);
  }
  /* Undo the global toggle styling inside the widget */
  altcha-widget :global(input::before) {
    inset: 0;
    border: 0;
  }
  altcha-widget :global(input::after) {
    content: none;
  }
  .label-row {
    display: flex;
    justify-content: space-between;
    align-items: baseline;
  }
  .label-row a {
    font-size: 13px;
    color: var(--accent-ink);
    text-decoration: none;
  }
  .label-row a:hover {
    text-decoration: underline;
  }
  .links {
    display: flex;
    justify-content: space-between;
    font-size: 13px;
  }
</style>
