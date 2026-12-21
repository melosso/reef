<script lang="ts">
  import { ChevronLeft, ChevronRight } from '@lucide/svelte';
  import { formatNumber } from '../lib/format';

  let {
    page = $bindable(),
    pageSize = $bindable(),
    total,
    pages,
    compact = false,
    sizes = [25, 50, 100],
  }: {
    page: number;
    pageSize: number;
    total: number;
    pages: number;
    compact?: boolean;
    sizes?: number[];
  } = $props();
</script>

<div class={['pager', { compact }]}>
  <span class="muted total"><span class="num">{formatNumber(total)}</span> entries</span>
  <span class="spacer"></span>
  <label class={compact ? 'sr' : 'inline'} for="pager-size">Rows per page</label>
  <select
    id="pager-size"
    class="size"
    value={String(pageSize)}
    onchange={(e) => {
      pageSize = Number(e.currentTarget.value);
      page = 1;
    }}
  >
    {#each sizes as n (n)}<option value={String(n)}>{n}</option>{/each}
  </select>
  <button type="button" class="btn icon" aria-label="Previous page" disabled={page <= 1} onclick={() => page--}>
    <ChevronLeft size={15} />
  </button>
  {#if compact}
    <input
      type="text"
      inputmode="numeric"
      aria-label="Page number"
      value={page}
      onfocus={(e) => e.currentTarget.select()}
      onkeydown={(e) => {
        if (e.key === 'Enter') e.currentTarget.blur();
      }}
      onchange={(e) => {
        page = Number(e.currentTarget.value);
        e.currentTarget.value = String(page);
      }}
    />
    <span class="num">/ {formatNumber(pages)}</span>
  {:else}
    <span class="num">{page} / {Math.max(1, pages)}</span>
  {/if}
  <button type="button" class="btn icon" aria-label="Next page" disabled={page >= pages} onclick={() => page++}>
    <ChevronRight size={15} />
  </button>
</div>

<style>
  .pager {
    display: flex;
    align-items: center;
    gap: 8px;
  }
  .compact {
    flex-wrap: wrap;
    gap: 6px;
    font-size: 12px;
  }
  .compact .total {
    width: 100%;
    order: -1;
  }
  .compact .size {
    order: -1;
    padding-inline: 6px;
  }
  .compact input {
    width: 7ch;
    padding-inline: 4px;
    text-align: center;
    font-variant-numeric: tabular-nums;
  }
  .spacer {
    flex: 1;
  }
  .inline {
    margin: 0;
    font-weight: 400;
    color: var(--muted);
  }
  .size {
    width: auto !important;
  }
</style>
