<script lang="ts">
  import Page from '../components/Page.svelte';
  import { route } from '../lib/router.svelte';
</script>

<Page crumbs={[{ label: 'Page not found' }]}>
  <div class="empty-state">
    <p>No page exists at <strong>{route.path}</strong>.</p>
    <a class="btn" href="/workflows">Open overview</a>
  </div>
</Page>
