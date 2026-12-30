<script lang="ts">
  import { startMapping, type Path } from '../lib/mapping';
  import { isEmpty, isSimple, valueText } from '../lib/valueText';
  import ValueTree from './ValueTree.svelte';

  let { value, path, mappable = false }: { value: object; path: Path; mappable?: boolean } = $props();

  // Long lists would freeze the editor
  const LIMIT = 100;
  let all = $state(false);
  const entries = $derived(Object.entries(value));
  const shown = $derived(all ? entries : entries.slice(0, LIMIT));
  const pathOf = (key: string): Path => [...path, Array.isArray(value) ? Number(key) : key];
</script>

<ul>
  {#each shown as [key, child] (key)}
    <li>
      <span class="key" role="presentation" draggable={mappable} ondragstart={(e) => startMapping(e, pathOf(key))}>
        {key}
      </span>{#if isSimple(child)}:
        <span class={{ blank: isEmpty(child) }}>{valueText(child)}</span>
      {:else}
        <ValueTree value={child} path={pathOf(key)} {mappable} />
      {/if}
    </li>
  {/each}
</ul>
{#if shown.length < entries.length}
  <button type="button" class="btn ghost" onclick={() => (all = true)}>Show {entries.length - shown.length} more</button>
{/if}

<style>
  ul {
    margin: 0;
    padding: 0;
    list-style: none;
  }
  ul :global(ul) {
    padding-left: 12px;
  }
  .key {
    color: var(--soft);
    font-weight: 500;
  }
  .key[draggable='true'] {
    cursor: grab;
  }
  .key[draggable='true']:hover {
    background: var(--accent-soft);
  }
  .blank {
    color: var(--muted);
    font-style: italic;
  }
</style>
