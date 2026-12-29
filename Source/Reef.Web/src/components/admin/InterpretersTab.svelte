<script lang="ts">
  import RetryLoad from '../RetryLoad.svelte';
  import SortButton from '../SortButton.svelte';
  import { sorting } from '../../lib/sorting.svelte';
  import StatusMark from '../StatusMark.svelte';
  import { api } from '../../lib/api';
  import type { Interpreter } from '../../models/Interpreter';
  import { notify } from '../../lib/notify';

  let list = $state<Interpreter[]>([]);
  let busy = $state<string | null>(null);

  let loaded = $state(false);
  let failed = $state(false);

  async function load() {
    try {
      list = await api.get<Interpreter[]>('/api/admin/interpreters');
      loaded = true;
      failed = false;
    } catch (e) {
      failed = !loaded;
      notify.fail(e);
    }
  }

  $effect(() => {
    load();
  });

  async function test(name: string) {
    busy = name;
    try {
      const s = await api.post<Interpreter>(`/api/admin/interpreters/${name}/test`);
      (s.available ? notify.success : notify.error)(`${s.displayName} is ${s.available ? 'available' : 'not available'}`);
      await load();
    } catch (e) {
      notify.fail(e);
    } finally {
      busy = null;
    }
  }
  const sort = sorting('interpreters');
  const sorted = $derived(
    sort.apply(list, {
      name: (r) => r.displayName ?? r.name,
      status: (r) => Number(!r.available),
      details: (r) => (r.available ? r.output : r.error),
    }),
  );
</script>

<p class="muted">Interpreters run pre-processing and post-processing scripts on this host.</p>
<div class="table-wrap">
  <table class="data">
    <thead>
      <tr>
        <th aria-sort={sort.aria('name')}><SortButton {sort} key="name" label="Interpreter" /></th><th aria-sort={sort.aria('status')}>
          <SortButton {sort} key="status" label="Status" />
        </th><th aria-sort={sort.aria('details')}><SortButton {sort} key="details" label="Details" /></th><th>
          <span class="sr">Actions</span>
        </th>
      </tr>
    </thead>
    <tbody>
      {#each sorted as i (i.name)}
        <tr>
          <td class="strong">{i.displayName ?? i.name}</td>
          <td><StatusMark kind={i.available ? 'ok' : 'off'} label={i.available ? 'Available' : 'Not available'} /></td>
          <td class="muted">{i.available ? i.output || '' : i.error || 'Not installed on this host'}</td>
          <td class="actions"><button type="button" class="btn" aria-busy={busy === i.name} onclick={() => test(i.name)}>Test</button></td>
        </tr>
      {:else}
        <tr>
          <td colspan="4" class="empty">
            {#if failed}<RetryLoad what="interpreters" onretry={load} />
            {:else if !loaded}Loading interpreters
            {:else}No interpreters{/if}
          </td>
        </tr>
      {/each}
    </tbody>
  </table>
</div>

<style>
  .strong {
    font-weight: 500;
  }
</style>
