<script lang="ts">
  import { ChevronLeft } from '@lucide/svelte';
  import AuthCard from '../components/AuthCard.svelte';
</script>

<AuthCard title="Recover password">
  <h1>Recover password</h1>
  <p>Please contact your admin. Your password can only be reset by an administrator.</p>
  <a class="back" href="/login"><ChevronLeft size={16} aria-hidden="true" />Back to sign in</a>
</AuthCard>

<style>
  p {
    margin: 0;
    font-size: 14px;
    line-height: 1.55;
    color: var(--soft);
  }
</style>
