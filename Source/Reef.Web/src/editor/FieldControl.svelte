<script lang="ts">
  import { Info, Plus, X } from '@lucide/svelte';
  import { dropColumn, refuseMapping } from '../lib/mapping';
  import { hideStored, keepStored, STORED, STORED_HINT, STORED_VALUES_HINT, storedNames } from '../lib/storedSecret';
  import { tooltip } from '../lib/tooltip';
  import CodeEditor from './CodeEditor.svelte';
  import { defaultsFor, getPath, listOf, setPath, suggestions, textOf } from './config';
  import ModelConnect from './ModelConnect.svelte';
  import { addModelSecret, loadModels } from './options';
  import type { OptionRecord } from '../models/OptionRecord';
  import type { CatalogField, Config, FieldOption, Options } from './types';

  let {
    field,
    config,
    options,
    error,
    columns = [],
    onchange,
  }: {
    field: CatalogField;
    config: Config;
    options: Options;
    error?: string;
    columns?: string[];
    onchange: (structural: boolean) => void;
  } = $props();

  const id = $derived(`f-${field.key.replace(/\W/g, '-')}`);
  const value = $derived(getPath(config, field.key) ?? field.default);
  const shown = $derived(value === STORED ? '' : textOf(value));
  const placeholder = $derived(value === STORED && !error ? STORED_HINT : field.placeholder);
  const choices = $derived<FieldOption[]>(field.optionsSource ? (options[field.optionsSource] ?? []) : (field.options ?? []));
  // Text that is not valid JSON yet keeps the names of the last valid value
  let lastNames: string[] = [];
  const names = $derived.by(() => {
    if (typeof value !== 'string') lastNames = storedNames(value);
    return lastNames;
  });
  const hint = $derived(
    [field.tooltip, field.kind === 'json' && names.length && STORED_VALUES_HINT, ...choices.map((o) => o.disabledReason)]
      .filter(Boolean)
      .join(' '),
  );
  const secretId = $derived(field.optionsSource === 'models' ? textOf(config.SecretId) : '');
  let connecting = $state(false);
  let models = $state.raw<FieldOption[]>([]);
  const suggested = $derived(suggestions(field, textOf(value), columns));
  const picked = $derived(listOf(value));
  const source = $derived(field.columns?.find((c) => c.format === 'column' || c.format === 'newColumn'));
  const unmapped = $derived(source ? columns.filter((c) => !rows().some((r) => r[source.key] === c)) : []);
  const hasEmpty = $derived(choices.some((o) => o.value === ''));

  $effect(() => {
    const [id, format, path] = [secretId, textOf(config.Provider), textOf(config.Path)];
    let current = true;
    models = [];
    // Delay: the path changes with each key press
    const timer =
      id &&
      setTimeout(async () => {
        const found = await loadModels(id, format, path);
        if (current) models = found;
      }, 200);
    return () => {
      current = false;
      clearTimeout(timer || undefined);
    };
  });

  function connected(secret: OptionRecord, path: string) {
    addModelSecret(options, secret);
    setPath(config, 'Path', path || undefined);
    connecting = false;
    commit(secret.id, true);
  }

  function commit(next: unknown, structural = false) {
    setPath(config, field.key, next);
    onchange(structural);
  }

  function emptyLabel(): string {
    if (!field.required) return 'None';
    return choices.length === 0 ? 'Nothing to choose yet' : 'Choose';
  }

  function jsonText(v: unknown): string {
    if (v === undefined || v === null) return '';
    return typeof v === 'string' ? v : JSON.stringify(v, null, 2);
  }

  function rows(): Config[] {
    return Array.isArray(value) ? value : [];
  }

  function addColumns() {
    const required = (field.columns ?? []).filter((c) => c.required);
    const added = unmapped.map((name) => ({
      ...defaultsFor(field.columns ?? []),
      ...Object.fromEntries(required.map((c) => [c.key, name])),
    }));
    updateRows([...rows(), ...added], true);
  }

  function updateRows(next: Config[], structural = false) {
    commit(next.length ? next : undefined, structural);
  }
</script>

{#if field.kind === 'bool'}
  <label class="check" for={id} {@attach tooltip(() => (error ? { text: error, placement: 'top-start' } : null))}>
    <input
      {id}
      type="checkbox"
      role="switch"
      checked={value === true}
      aria-invalid={error ? 'true' : undefined}
      onchange={(e) => commit(e.currentTarget.checked, true)}
    />
    <span class={{ invalid: !!error }}>{field.label}</span>
    {#if hint}<span class="hint" {@attach tooltip(() => ({ text: hint, placement: 'left' }))}>
        <Info size={13} />
      </span>{/if}
  </label>
{:else}
  <div class="field" role="presentation" ondragover={(e) => refuseMapping(e, field.kind)}>
    <label for={id} class={{ invalid: !!error }} {@attach tooltip(() => (error ? { text: error, placement: 'top-start' } : null))}>
      {field.label}{#if field.required}<span class="req" aria-hidden="true">*</span>{/if}
      {#if hint}<span class="hint" {@attach tooltip(() => ({ text: hint, placement: 'left' }))}>
          <Info size={13} />
        </span>{/if}
      {#if field.optionsSource === 'model-secrets' && choices.length}
        <button type="button" class="btn ghost new" aria-expanded={connecting} onclick={() => (connecting = !connecting)}>
          {connecting ? 'Cancel' : 'New provider'}
        </button>
      {/if}
    </label>
    {#if field.optionsSource === 'model-secrets' && (connecting || !choices.length)}
      <ModelConnect taken={(name) => choices.some((o) => o.label.startsWith(`${name} (`))} onsaved={connected} />
    {:else if field.kind === 'select'}
      <select
        {id}
        aria-invalid={error ? 'true' : undefined}
        value={textOf(value)}
        onchange={(e) => {
          const raw = e.currentTarget.value;
          commit(raw === '' && !hasEmpty ? undefined : raw, true);
        }}
      >
        {#if !hasEmpty}<option value="">{emptyLabel()}</option>{/if}
        {#each choices as option (option.value)}<option value={textOf(option.value)} disabled={!!option.disabledReason}>
            {option.label}
          </option>{/each}
      </select>
    {:else if models.length}
      <select
        {id}
        aria-invalid={error ? 'true' : undefined}
        value={textOf(value)}
        onchange={(e) => commit(e.currentTarget.value || undefined)}
      >
        <option value="">Choose</option>
        {#if value && !models.some((m) => m.value === value)}<option value={textOf(value)}>{textOf(value)}</option>{/if}
        {#each models as option (option.value)}<option value={option.value}>{option.value}</option>{/each}
      </select>
    {:else if field.kind === 'code'}
      <CodeEditor
        {id}
        label={field.label}
        value={textOf(value)}
        language={/query|sql/i.test(field.key) ? 'sql' : field.key === 'Code' ? 'javascript' : 'plain'}
        placeholder={field.placeholder}
        invalid={!!error}
        onchange={(v) => commit(v || undefined)}
      />
    {:else if field.kind === 'textarea'}
      <textarea
        {id}
        rows="3"
        {placeholder}
        aria-invalid={error ? 'true' : undefined}
        spellcheck="false"
        value={shown}
        oninput={(e) => commit(e.currentTarget.value || undefined)}></textarea>
    {:else if field.kind === 'json' && field.options}
      <div class="picks" {id} role="group" aria-label={field.label}>
        {#each new Set([...field.options.map((o) => String(o.value)), ...picked]) as name (name)}
          <label class="check">
            <input
              type="checkbox"
              checked={picked.includes(name)}
              onchange={(e) => {
                const next = e.currentTarget.checked ? [...picked, name] : picked.filter((p) => p !== name);
                commit(next.length ? next : undefined);
              }}
            />{name}
          </label>
        {/each}
      </div>
    {:else if field.kind === 'json'}
      <textarea
        {id}
        rows="4"
        placeholder={field.placeholder || '{ }'}
        aria-invalid={error ? 'true' : undefined}
        spellcheck="false"
        value={jsonText(hideStored(value))}
        oninput={(e) => {
          const text = e.currentTarget.value.trim();
          if (!text) return commit(undefined);
          try {
            commit(keepStored(JSON.parse(text), names));
          } catch {
            commit(text);
          }
        }}></textarea>
    {:else if field.kind === 'number'}
      <input
        {id}
        type="number"
        inputmode="numeric"
        placeholder={field.placeholder}
        aria-invalid={error ? 'true' : undefined}
        value={textOf(value)}
        oninput={(e) => commit(e.currentTarget.value === '' ? undefined : Number(e.currentTarget.value))}
      />
    {:else if field.kind === 'list'}
      <input
        {id}
        type="text"
        placeholder={field.placeholder}
        aria-invalid={error ? 'true' : undefined}
        value={Array.isArray(value) ? value.join(', ') : textOf(value)}
        oninput={(e) => {
          const items = e.currentTarget.value
            .split(',')
            .map((s) => s.trim())
            .filter(Boolean);
          commit(items.length ? items : undefined);
        }}
      />
    {:else if field.kind === 'table'}
      <div class="table" {id} aria-invalid={error ? 'true' : undefined}>
        <table>
          <thead>
            <tr>
              {#each field.columns ?? [] as column (column.key)}<th
                  class={{ bool: column.kind === 'bool' }}
                  {@attach tooltip(() => column.tooltip)}
                >
                  {column.label}
                </th>{/each}
              <th class="act"><span class="sr">Actions</span></th>
            </tr>
          </thead>
          <tbody>
            {#each rows() as row, index (index)}
              <tr>
                {#each field.columns ?? [] as column (column.key)}
                  <td class={{ bool: column.kind === 'bool' }}>
                    {#if column.kind === 'bool'}
                      <input
                        type="checkbox"
                        role="switch"
                        aria-label={column.label}
                        checked={row[column.key] === true}
                        onchange={(e) => {
                          row[column.key] = e.currentTarget.checked;
                          updateRows(rows());
                        }}
                      />
                    {:else if column.kind === 'select'}
                      {const colChoices = $derived(column.optionsSource ? (options[column.optionsSource] ?? []) : (column.options ?? []))}
                      <select
                        aria-label={column.label}
                        value={textOf(row[column.key])}
                        onchange={(e) => {
                          const raw = e.currentTarget.value;
                          if (raw) row[column.key] = raw;
                          else delete row[column.key];
                          updateRows(rows());
                        }}
                      >
                        {#if !colChoices.some((o) => o.value === '')}<option value="">Choose</option>{/if}
                        {#each colChoices as option (option.value)}<option value={textOf(option.value)} disabled={!!option.disabledReason}>
                            {option.label}
                          </option>{/each}
                      </select>
                    {:else}
                      <input
                        type="text"
                        aria-label={column.label}
                        list={column === source && columns.length ? `${id}-list` : undefined}
                        placeholder={row[column.key] === STORED ? 'Stored' : undefined}
                        value={row[column.key] === STORED ? '' : textOf(row[column.key])}
                        oninput={(e) => {
                          row[column.key] = e.currentTarget.value;
                          updateRows(rows());
                        }}
                        ondrop={(e) =>
                          dropColumn(e, column.format, row[column.key] === STORED ? '' : textOf(row[column.key]), (path) => {
                            row[column.key] = path;
                            updateRows(rows());
                          })}
                      />
                    {/if}
                  </td>
                {/each}
                <td class="act">
                  <button
                    type="button"
                    class="btn ghost icon"
                    aria-label="Remove row"
                    onclick={() => {
                      const next = rows().slice();
                      next.splice(index, 1);
                      updateRows(next, true);
                    }}
                  >
                    <X size={14} />
                  </button>
                </td>
              </tr>
            {/each}
          </tbody>
        </table>
        <button type="button" class="btn ghost add" onclick={() => updateRows([...rows(), defaultsFor(field.columns ?? [])], true)}>
          <Plus size={14} />Add row
        </button>
        {#if unmapped.length}
          <button type="button" class="btn ghost add" onclick={addColumns}><Plus size={14} />Add input columns</button>
        {/if}
        {#if source}
          <datalist id="{id}-list">
            {#each columns as name (name)}<option value={name}></option>{/each}
          </datalist>
        {/if}
      </div>
    {:else}
      <input
        {id}
        type={field.kind === 'password' ? 'password' : field.format === 'email' ? 'email' : 'text'}
        autocomplete={field.kind === 'password' ? 'new-password' : 'off'}
        {placeholder}
        list={suggested.length ? `${id}-list` : undefined}
        aria-invalid={error ? 'true' : undefined}
        value={shown}
        oninput={(e) => commit(e.currentTarget.value === '' ? undefined : e.currentTarget.value)}
        ondrop={(e) => dropColumn(e, field.format, shown, commit)}
      />
      {#if suggested.length}
        <datalist id="{id}-list">
          {#each suggested as option (option.value)}<option value={option.value}>{option.label}</option>{/each}
        </datalist>
      {/if}
    {/if}
  </div>
{/if}

<style>
  label {
    display: flex;
    align-items: center;
    gap: 4px;
  }
  .check {
    gap: 8px;
  }
  .new {
    margin-left: auto;
    padding: 2px 6px;
    font-size: 12px;
  }
  .req {
    color: var(--err);
  }
  .hint {
    color: var(--muted);
    display: inline-flex;
    cursor: help;
  }
  .invalid {
    color: var(--err);
  }
  .table {
    border: 1px solid var(--line-strong);
    border-radius: var(--radius);
    overflow-x: auto;
  }
  .table[aria-invalid='true'] {
    border-color: var(--err);
  }
  table {
    width: 100%;
    border-collapse: collapse;
  }
  th {
    font-size: 12px;
    font-weight: 500;
    color: var(--muted);
    text-align: left;
    padding: 6px 8px;
    border-bottom: 1px solid var(--line);
    white-space: nowrap;
  }
  td {
    padding: 4px 6px;
    border-bottom: 1px solid var(--line);
  }
  td input:not([type='checkbox']),
  td select {
    padding: 5px 7px !important;
  }
  .bool {
    width: 1%;
    text-align: center;
  }
  .act {
    width: 1%;
  }
  .picks {
    display: flex;
    gap: 16px;
  }
  .add {
    margin: 4px;
  }
</style>
