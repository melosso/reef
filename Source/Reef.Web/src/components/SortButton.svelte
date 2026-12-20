<script lang="ts">
  import { ChevronDown, ChevronUp } from '@lucide/svelte';
  import type { sorting } from '../lib/sorting.svelte';

  let { sort, key, label, onsort }: { sort: ReturnType<typeof sorting>; key: string; label: string; onsort?: () => void } = $props();
  const order = $derived(sort.aria(key));
</script>

<button
  type="button"
  onclick={() => {
    sort.toggle(key);
    onsort?.();
  }}
>
  {label}{#if order === 'ascending'}<ChevronUp size={12} />{:else if order}<ChevronDown size={12} />{/if}
</button>
