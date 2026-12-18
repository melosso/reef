<script lang="ts">
  import { onMount } from 'svelte';
  import AuthCard from '../components/AuthCard.svelte';
  import { clearSession } from '../lib/session.svelte';
  import { navigate } from '../lib/router.svelte';

  onMount(() => {
    fetch('/api/auth/logout', { method: 'POST', credentials: 'same-origin' }).catch(() => {});
    clearSession();
    const timer = setTimeout(() => navigate('/login', true), 1200);
    return () => clearTimeout(timer);
  });
</script>

<AuthCard title="Signed out">
  <h1>Signed out</h1>
  <a href="/login">Sign in again</a>
</AuthCard>
