<script lang="ts">
  import { Download, Eye, Pencil, Plus, Trash2 } from '@lucide/svelte';
  import Sheet from '../Sheet.svelte';
  import { api, download } from '../../lib/api';
  import { confirm } from '../../lib/confirm.svelte';
  import { mcpSettings } from '../../lib/mcpSettings.svelte';
  import { notify } from '../../lib/notify';
  import { tooltip } from '../../lib/tooltip';
  import { unsavedChanges } from '../../lib/unsavedChanges.svelte';

  type Form =
    | { kind: 'preference'; index: number; content: string }
    | { kind: 'skill'; name: string | null; content: string }
    | { kind: 'builtin'; content: string };

  const BUILT_IN = 'reef-workflows';
  const settings = mcpSettings();
  let loading = $state(true);
  let suggestions = $state<string[]>([]);
  let form = $state<Form | null>(null);
  const changes = unsavedChanges(() => form);
  const unused = $derived(suggestions.filter((s) => !settings.current?.preferences.includes(s)));
  const title = $derived.by(() => {
    if (form?.kind === 'builtin') return BUILT_IN;
    if (form?.kind === 'skill') return form.name ?? 'New skill';
    return form && form.index >= 0 ? 'Edit preference' : 'New preference';
  });

  async function load() {
    loading = true;
    await settings.load();
    loading = false;
  }

  $effect(() => {
    load();
  });

  function open(next: Form) {
    form = next;
    changes.markSaved();
  }

  function newPreference() {
    open({ kind: 'preference', index: -1, content: '' });
    api
      .get<string[]>('/api/admin/mcp/preference-suggestions')
      .then((rows) => (suggestions = rows))
      .catch(() => (suggestions = []));
  }

  async function view() {
    try {
      open({ kind: 'builtin', content: await api.get<string>('/api/admin/mcp/skill') });
    } catch (e) {
      notify.fail(e);
    }
  }

  async function close() {
    if (await changes.canDiscard()) form = null;
  }

  async function save(e: SubmitEvent) {
    e.preventDefault();
    if (!form || form.kind === 'builtin' || !settings.current) return;
    if (form.kind === 'skill') {
      if (await settings.saveSkill(form.name, form.content)) form = null;
      return;
    }
    const preferences = [...settings.current.preferences];
    preferences[form.index < 0 ? preferences.length : form.index] = form.content;
    if (await settings.save({ preferences })) form = null;
  }

  async function removePreference(index: number) {
    if (
      !(await confirm({
        title: 'Delete this preference?',
        message: 'MCP clients will no longer receive this preference.',
        confirm: 'Delete preference',
        danger: true,
      }))
    )
      return;
    await settings.save({ preferences: settings.current!.preferences.filter((_, i) => i !== index) });
  }

  async function removeSkill(name: string) {
    if (
      !(await confirm({
        title: `Delete ${name}?`,
        message: 'MCP clients will no longer be able to load this skill.',
        confirm: 'Delete skill',
        danger: true,
      }))
    )
      return;
    await settings.save({ skills: Object.fromEntries(Object.entries(settings.current!.skills).filter(([key]) => key !== name)) });
  }

  async function upload(file?: File) {
    if (!file || !form) return;
    try {
      form.content = await file.text();
    } catch (e) {
      notify.fail(e);
    }
  }
</script>

{#snippet action(label: string, Icon: typeof Pencil, target: string, onclick: () => void, danger = false)}
  <button
    type="button"
    class={['btn ghost icon', { danger }]}
    aria-label="{label} {target}"
    disabled={settings.busy}
    {@attach tooltip(() => label)}
    {onclick}
  >
    <Icon size={15} />
  </button>
{/snippet}

{#if settings.current}
  <div class="toolbar">
    <h2 {@attach tooltip(() => 'Instructions every MCP client follows on this instance')}>Preferences</h2>
    {#if !settings.current.sharePreferences}<span class="muted">Not shared. Turn on in <a href="/admin/mcp">MCP</a></span>{/if}
    <span class="spacer"></span>
    <button type="button" class="btn" onclick={newPreference}><Plus size={15} />New preference</button>
  </div>
  <div class="table-wrap">
    <table class="data">
      <thead><tr><th>Instruction</th><th><span class="sr">Actions</span></th></tr></thead>
      <tbody>
        {#each settings.current.preferences as preference, i (i)}
          <tr>
            <td class="text">{preference}</td>
            <td class="actions">
              {@render action('Edit', Pencil, preference, () => open({ kind: 'preference', index: i, content: preference }))}
              {@render action('Delete', Trash2, preference, () => removePreference(i), true)}
            </td>
          </tr>
        {:else}
          <tr><td colspan="2" class="empty">No preferences</td></tr>
        {/each}
      </tbody>
    </table>
  </div>

  <div class="toolbar second">
    <h2 {@attach tooltip(() => 'Markdown guides MCP clients load when a task needs them')}>Skills</h2>
    <span class="spacer"></span>
    <button type="button" class="btn" onclick={() => open({ kind: 'skill', name: null, content: '---\nname: \ndescription: \n---\n\n' })}>
      <Plus size={15} />New skill
    </button>
  </div>
  <div class="table-wrap">
    <table class="data">
      <thead><tr><th>Name</th><th>Source</th><th><span class="sr">Actions</span></th></tr></thead>
      <tbody>
        <tr>
          <td class="strong">{BUILT_IN}</td>
          <td class="muted">Built in</td>
          <td class="actions">{@render action('View', Eye, BUILT_IN, view)}</td>
        </tr>
        {#each Object.keys(settings.current.skills).sort() as name (name)}
          <tr>
            <td class="strong">{name}</td>
            <td>Custom</td>
            <td class="actions">
              {@render action('Edit', Pencil, name, () => open({ kind: 'skill', name, content: settings.current!.skills[name] }))}
              {@render action('Delete', Trash2, name, () => removeSkill(name), true)}
            </td>
          </tr>
        {/each}
      </tbody>
    </table>
  </div>
{:else if loading}
  <p class="muted">Loading context</p>
{:else}
  <div><button type="button" class="btn" onclick={load}>Retry loading context</button></div>
{/if}

{#if form}
  <Sheet {title} onclose={close}>
    {#if form.kind === 'builtin'}
      <div class="document">{form.content}</div>
    {:else}
      <form id="context-form" class="fields" onsubmit={save}>
        {#if form.kind === 'skill'}
          <div class="field">
            <label for="c-file">Import SKILL.md</label><input
              id="c-file"
              type="file"
              accept=".md,text/markdown"
              onchange={(e) => upload(e.currentTarget.files?.[0])}
            />
          </div>
        {/if}
        <div class="field">
          <label for="c-content">{form.kind === 'skill' ? 'Document' : 'Instruction'}</label><textarea
            id="c-content"
            rows={form.kind === 'skill' ? 20 : 5}
            placeholder={form.kind === 'skill' ? undefined : 'Deliver files to the SFTP destination'}
            bind:value={form.content}></textarea>
        </div>
        {#if form.kind === 'preference' && form.index < 0 && unused.length}
          <div class="suggestions">
            <span class="section-title" {@attach tooltip(() => 'Based on the steps in your workflows')}>Suggestions</span>
            {#each unused as suggestion (suggestion)}
              <button type="button" class="btn ghost" onclick={() => (form!.content = suggestion)}>{suggestion}</button>
            {/each}
          </div>
        {/if}
      </form>
    {/if}
    {#snippet footer()}
      {#if form?.kind === 'builtin'}
        <button type="button" class="btn" onclick={() => download('/api/admin/mcp/skill', 'SKILL.md').catch(notify.fail)}>
          <Download size={15} />Download
        </button>
      {:else}
        <button type="button" class="btn" onclick={close}>Cancel</button>
        <button type="submit" form="context-form" class="btn primary" disabled={settings.busy} aria-busy={settings.busy}>Save</button>
      {/if}
    {/snippet}
  </Sheet>
{/if}

<style>
  h2 {
    font-size: 14px;
  }
  .second {
    margin-top: 12px;
  }
  .strong {
    font-weight: 500;
  }
  .text,
  .document {
    white-space: pre-wrap;
    overflow-wrap: anywhere;
  }
  .suggestions {
    display: flex;
    flex-direction: column;
    align-items: flex-start;
    gap: 4px;
  }
  .suggestions .btn {
    margin-left: -12px;
    text-align: left;
    white-space: normal;
  }
</style>
