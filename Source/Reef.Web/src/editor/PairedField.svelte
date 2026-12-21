<script lang="ts">
  import FieldControl from './FieldControl.svelte';
  import { getPath, setPath, textOf } from './config';
  import type { CatalogField, Config, Options } from './types';

  let {
    field,
    column,
    mode,
    config,
    options,
    error,
    columns,
    onchange,
  }: {
    field: CatalogField;
    column: CatalogField;
    mode?: CatalogField;
    config: Config;
    options: Options;
    error?: string;
    columns: string[];
    onchange: (key: string) => void;
  } = $props();

  const name = $props.id();
  let picked = $state(false);
  let removed: unknown;
  const byColumn = $derived(
    mode ? textOf(getPath(config, mode.key) ?? mode.default) === 'Column' : picked || !!textOf(getPath(config, column.key)),
  );
  const active = $derived(byColumn ? { ...column, label: field.label } : field);

  function choose(toColumn: boolean) {
    if (mode) setPath(config, mode.key, toColumn ? 'Column' : 'Fixed');
    else {
      picked = toColumn;
      // Remove the column because a filled one wins
      if (!toColumn) removed = getPath(config, column.key);
      setPath(config, column.key, toColumn ? removed : undefined);
    }
    onchange(field.key);
    onchange(column.key);
  }
</script>

<div class="paired">
  <div class="source" role="radiogroup" aria-label="{field.label} source">
    <label><input class="sr" type="radio" {name} checked={!byColumn} onchange={() => choose(false)} />Fixed</label>
    <label><input class="sr" type="radio" {name} checked={byColumn} onchange={() => choose(true)} />Column</label>
  </div>
  <FieldControl field={active} {config} {options} {error} {columns} onchange={() => onchange(active.key)} />
</div>

<style>
  .paired {
    position: relative;
  }
  .source {
    position: absolute;
    top: 0;
    right: 0;
    display: flex;
    gap: 12px;
  }
  .source label {
    position: relative;
    margin: 0;
    font-size: 12px;
    font-weight: 400;
    color: var(--muted);
    border-bottom: 1px solid transparent;
    cursor: pointer;
  }
  .source label:hover {
    color: var(--ink);
  }
  .source label:has(:checked) {
    color: var(--ink);
    border-bottom-color: var(--accent);
  }
  .source label:has(:focus-visible) {
    outline: 2px solid var(--accent);
    outline-offset: 2px;
  }
</style>
