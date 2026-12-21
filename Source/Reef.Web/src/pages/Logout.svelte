<script lang="ts">
  import { onMount } from 'svelte';
  import { ChevronLeft } from '@lucide/svelte';
  import AuthCard from '../components/AuthCard.svelte';
  import { clearSession } from '../lib/session.svelte';
  import { navigate } from '../lib/router.svelte';
  import { notify } from '../lib/notify';

  let status = $state<'pending' | 'done' | 'failed'>('pending');
  let timer: ReturnType<typeof setTimeout>;
  let active = true;

  async function signOut() {
    status = 'pending';
    const response = await fetch('/api/auth/logout', { method: 'POST', credentials: 'same-origin', keepalive: true }).catch(() => null);
    if (!active) return;
    if (!response?.ok) {
      status = 'failed';
      notify.error('Could not sign out. Try again.');
      return;
    }
    status = 'done';
    timer = setTimeout(() => navigate('/login', true), 1200);
  }

  onMount(() => {
    clearSession();
    void signOut();
    return () => {
      active = false;
      clearTimeout(timer);
    };
  });
</script>

<AuthCard title={status === 'done' ? 'Signed out' : status === 'failed' ? 'Sign out failed' : 'Signing out…'}>
  {#if status === 'done'}
    <a class="back" href="/login"><ChevronLeft size={16} aria-hidden="true" />Back to sign in</a>
  {:else if status === 'failed'}
    <button class="btn full" onclick={signOut}>Retry sign out</button>
  {/if}
</AuthCard>
