<script lang="ts">
  import { onMount } from 'svelte';
  import { api } from '../lib/api';
  import type { Secret } from '../models/Secret';

  let { onpick }: { onpick: (reference: string) => void } = $props();
  let names = $state<string[]>([]);

  onMount(() => {
    api
      .get<Secret[]>('/api/secrets')
      .then((all) => (names = all.filter((s) => s.type === 'ConnectionPassword').map((s) => s.name)))
      .catch(() => {});
  });
</script>

{#if names.length}
  <select
    class="secret"
    aria-label="Insert secret"
    value=""
    onchange={(e) => {
      onpick(`{{secret:${e.currentTarget.value}}}`);
      e.currentTarget.value = '';
    }}
  >
    <option value="" disabled>Insert secret</option>
    {#each names as name (name)}<option value={name}>{name}</option>{/each}
  </select>
{/if}

<style>
  .secret {
    width: auto;
    max-width: 180px;
    margin-left: auto;
    font-size: 12px;
  }
</style>
