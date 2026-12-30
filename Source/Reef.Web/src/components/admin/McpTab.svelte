<script lang="ts">
  import { Copy } from '@lucide/svelte';
  import McpClients from './McpClients.svelte';
  import { api } from '../../lib/api';
  import { mcpSettings } from '../../lib/mcpSettings.svelte';
  import { copyText, notify } from '../../lib/notify';
  import { tooltip } from '../../lib/tooltip';
  import { unsavedChanges } from '../../lib/unsavedChanges.svelte';
  import type { McpSettings } from '../../models/McpSettings';
  import type { McpWorkflow } from '../../models/McpWorkflow';

  const url = `${location.origin}/mcp`;
  const settings = mcpSettings();
  let form = $state<McpSettings | null>(null);
  let workflows = $state<McpWorkflow[]>([]);
  let loading = $state(true);
  const changes = unsavedChanges(() => form);

  function reset() {
    form = settings.current ? structuredClone($state.snapshot(settings.current)) : null;
    // Workflows without a choice of their own follow the saved default
    for (const w of workflows) if (form) form.workflows[w.id] ??= form.shareNewWorkflows;
    changes.markSaved();
  }

  async function load() {
    loading = true;
    const [, rows] = await Promise.all([
      settings.load(),
      api.get<McpWorkflow[]>('/api/admin/mcp/workflows').catch((e) => {
        notify.fail(e, 'mcp-workflows');
        return [];
      }),
    ]);
    workflows = rows;
    reset();
    loading = false;
  }

  $effect(() => {
    load();
  });

  async function save(e: SubmitEvent) {
    e.preventDefault();
    if (form && (await settings.save($state.snapshot(form)))) reset();
  }
</script>

{#if form}
  <form class="fields" onsubmit={save}>
    <div class="toolbar">
      <label class="check"><input type="checkbox" role="switch" bind:checked={form.enabled} />MCP access enabled</label>
      <span class="spacer"></span>
      <button type="submit" class="btn primary" disabled={settings.busy} aria-busy={settings.busy}>Save settings</button>
    </div>

    <div class="settings-grid">
      <div class="fields">
        <section class="panel">
          <h2 class="panel-head">Connection</h2>
          <div class="panel-body field">
            <label for="m-url" {@attach tooltip(() => 'Uses Streamable HTTP. Clients send their key as a bearer token or in X-Api-Key')}>
              Server URL
            </label>
            <div class="inline">
              <input id="m-url" readonly value={url} /><button
                type="button"
                class="btn ghost icon"
                aria-label="Copy server URL"
                onclick={() => copyText(url)}
              >
                <Copy size={14} />
              </button>
            </div>
          </div>
        </section>

        <section class="panel">
          <h2 class="panel-head">Permissions</h2>
          <label
            class="check rule"
            {@attach tooltip(
              () =>
                'Clients can change and test shared workflows that are turned off, and share the drafts they create. Only a person can turn a workflow on',
            )}
          >
            Build workflows<input type="checkbox" role="switch" bind:checked={form.allowDrafts} />
          </label>
          <label
            class="check rule"
            {@attach tooltip(
              () =>
                'Requires Build workflows. Clients that can run and change workflows can run any command on the server as the Reef service account',
            )}
          >
            Build scripts<input type="checkbox" role="switch" bind:checked={form.allowScripts} />
          </label>
          <label
            class="check rule"
            {@attach tooltip(() => 'Clients with Change workflows can add preferences. Every client can read all preferences in Context')}
          >
            Add preferences<input type="checkbox" role="switch" bind:checked={form.sharePreferences} />
          </label>
        </section>
      </div>

      <section class="panel">
        <h2 class="panel-head">Workflows</h2>
        <label class="check rule">
          Expose new workflows<input type="checkbox" role="switch" bind:checked={form.shareNewWorkflows} />
        </label>
        <div class="list">
          {#each workflows as w (w.id)}
            <label class="check rule">{w.name}<input type="checkbox" role="switch" bind:checked={form.workflows[w.id]} /></label>
          {:else}
            <p class="muted rule">No workflows</p>
          {/each}
        </div>
      </section>
    </div>
  </form>

  <McpClients />
{:else if loading}
  <p class="muted">Loading MCP settings</p>
{:else}
  <div><button type="button" class="btn" onclick={load}>Retry loading settings</button></div>
{/if}

<style>
  .inline {
    display: flex;
    gap: 6px;
  }
  .panel .check {
    display: flex;
    align-items: center;
    justify-content: space-between;
  }
  .rule {
    padding: 10px 16px;
  }
  .rule + .rule,
  .list {
    border-top: 1px solid var(--line);
  }
  .list {
    max-height: 382px;
    overflow: auto;
  }
</style>
