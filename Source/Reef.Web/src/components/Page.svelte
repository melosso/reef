<script lang="ts">
  import type { Snippet } from 'svelte';
  import { tooltip } from '../lib/tooltip';
  import { route } from '../lib/router.svelte';
  import OverviewStats from './OverviewStats.svelte';
  import StatusMark from './StatusMark.svelte';

  interface Crumb {
    label: string;
    href?: string;
    value?: string;
    renaming?: boolean;
    running?: boolean;
    onrename?: (name: string) => void;
  }

  let {
    crumbs,
    tabs,
    bar = false,
    narrow = false,
    wide = false,
    status,
    actions,
    children,
  }: {
    crumbs: Crumb[];
    tabs?: { href: string; label: string }[];
    bar?: boolean;
    narrow?: boolean;
    wide?: boolean;
    status?: Snippet;
    actions?: Snippet;
    children: Snippet;
  } = $props();

  let renaming = $state(false);
  let asked = false;

  $effect(() => {
    if (asked || !crumbs.some((c) => c.renaming && c.onrename)) return;
    asked = true;
    renaming = true;
  });

  function commit(crumb: Crumb, input: HTMLInputElement) {
    if (!renaming) return;
    renaming = false;
    if (input.value !== (crumb.value ?? crumb.label)) crumb.onrename?.(input.value);
  }

  function autofocus(input: HTMLInputElement) {
    input.focus();
    input.select();
  }

  $effect(() => {
    document.title = `${crumbs[crumbs.length - 1].label} - Reef`;
  });
</script>

{#if bar}
  <div class="page">
    <header class="head">
      <div class="left">
        <nav aria-label="Breadcrumb" class="crumbs">
          {#each crumbs as crumb, i (i)}
            {#if i > 0}<span aria-hidden="true">/</span>{/if}
            {#if crumb.href && i < crumbs.length - 1}<a href={crumb.href}>{crumb.label}</a>
            {:else if crumb.onrename && renaming}<h1 class="title">
                <span class="sr">{crumb.label}</span>
                <input
                  class="rename"
                  aria-label="Name"
                  value={crumb.value ?? crumb.label}
                  {@attach autofocus}
                  onblur={(e) => commit(crumb, e.currentTarget)}
                  onkeydown={(e) => {
                    if (e.key === 'Enter') commit(crumb, e.currentTarget);
                    else if (e.key === 'Escape') renaming = false;
                  }}
                />
              </h1>
            {:else if crumb.onrename}<h1 class="title">
                <span
                  class="current editable"
                  role="button"
                  tabindex="0"
                  aria-current="page"
                  aria-keyshortcuts="F2"
                  {@attach tooltip(() => 'Double-click to rename')}
                  ondblclick={() => (renaming = true)}
                  onkeydown={(e) => {
                    if (!['F2', 'Enter', ' '].includes(e.key)) return;
                    e.preventDefault();
                    renaming = true;
                  }}
                >
                  {crumb.label}
                </span>
              </h1>
            {:else if i === crumbs.length - 1}<h1 class="title"><span class="current" aria-current="page">{crumb.label}</span></h1>
            {:else}<span class="current">{crumb.label}</span>{/if}
            {#if crumb.running}<span class="running" role="img" aria-label="Running" {@attach tooltip(() => 'Running')}>
                <StatusMark kind="run" />
              </span>{/if}
          {/each}
        </nav>
        {#if status}<div class="status">{@render status()}</div>{/if}
      </div>
      {#if actions}<div class="actions">{@render actions()}</div>{/if}
    </header>
    {@render children()}
  </div>
{:else}
  <div class="page doc">
    <div class={['column', { narrow, wide }]}>
      <header class="lead">
        <h1>{tabs ? crumbs[0].label : crumbs[crumbs.length - 1].label}</h1>
        {#if status}<div class="status">{@render status()}</div>{/if}
        {#if actions}<div class="actions">{@render actions()}</div>{/if}
      </header>
      {#if tabs}
        <OverviewStats />
        <nav class="tabs" aria-label={crumbs[0].label}>
          {#each tabs as tab (tab.href)}
            <a href={tab.href} aria-current={route.path === tab.href || route.path.startsWith(`${tab.href}/`) ? 'page' : undefined}>
              {tab.label}
            </a>
          {/each}
        </nav>
      {/if}
      {@render children()}
    </div>
  </div>
{/if}

<style>
  .head {
    height: 56px;
    flex: none;
    display: grid;
    grid-template-columns: minmax(0, 1fr) auto;
    align-items: center;
    gap: 14px;
    padding: 0 20px;
    background: var(--surface);
    border-bottom: 1px solid var(--line);
  }
  .crumbs {
    display: flex;
    align-items: center;
    gap: 8px;
    font-size: 14px;
    color: var(--muted);
    white-space: nowrap;
    min-width: 0;
    flex: 0 1 auto;
    overflow: hidden;
  }
  .crumbs a {
    color: var(--muted);
    text-decoration: none;
  }
  .crumbs a:hover {
    color: var(--ink);
  }
  .current {
    color: var(--ink);
    font-weight: 600;
    overflow: hidden;
    text-overflow: ellipsis;
  }
  .editable {
    cursor: text;
    line-height: 24px;
  }
  .title {
    display: flex;
    min-width: 0;
    font-size: 16px;
  }
  .running {
    flex: none;
  }
  .rename {
    font: inherit;
    font-weight: 600;
    min-width: 240px;
  }
  .rename:focus-visible {
    outline-offset: -2px;
  }
  .status {
    flex: none;
    font-size: 13px;
    color: var(--muted);
    white-space: nowrap;
  }
  .left {
    display: flex;
    align-items: center;
    gap: 14px;
    min-width: 0;
  }
  .doc {
    overflow: auto;
    background: var(--bg);
  }
  .column {
    width: 100%;
    max-width: 1200px;
    margin: 0 auto;
    padding: 32px 32px 48px;
    display: flex;
    flex-direction: column;
    gap: 16px;
  }
  .column.wide {
    max-width: 1440px;
  }
  @media (max-width: 1023px) {
    .column.wide {
      padding: 20px 16px 32px;
    }
  }
  .column.narrow {
    max-width: 840px;
  }
  .lead {
    display: flex;
    align-items: center;
    gap: 14px;
    min-height: 36px;
  }
  .lead h1 {
    font-size: 20px;
    font-weight: 600;
    letter-spacing: -0.01em;
    margin-right: auto;
  }
  .column > .tabs {
    margin-top: 8px;
  }
  .actions {
    display: flex;
    align-items: center;
    gap: 8px;
  }
  @media (max-width: 900px) {
    .crumbs a,
    .crumbs > span[aria-hidden='true'] {
      display: none;
    }
  }
</style>
