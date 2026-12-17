<script lang="ts">
  import type { Snippet } from 'svelte';
  import { Search } from '@lucide/svelte';
  import { openCommandBar } from '../lib/command.svelte';
  import AccountMenu from './AccountMenu.svelte';
  import { tooltip } from '../lib/tooltip';
  import { route } from '../lib/router.svelte';

  interface Crumb {
    label: string;
    href?: string;
    value?: string;
    renaming?: boolean;
    onrename?: (name: string) => void;
  }

  let {
    crumbs,
    tabs,
    status,
    actions,
    children,
  }: {
    crumbs: Crumb[];
    tabs?: { href: string; label: string }[];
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
    document.title = `${crumbs
      .map((c) => c.label)
      .reverse()
      .join(' · ')} · Reef`;
  });
</script>

<div class="page">
  <header class="head">
    <div class="left" class:stretch={tabs}>
      {#if tabs}
        <h1 class="title"><span class="current">{crumbs[0].label}</span></h1>
        <nav class="tabs" aria-label={crumbs[0].label}>
          {#each tabs as tab (tab.href)}
            <a href={tab.href} aria-current={route.path === tab.href || route.path.startsWith(`${tab.href}/`) ? 'page' : undefined}>
              {tab.label}
            </a>
          {/each}
        </nav>
      {:else}
        <nav aria-label="Breadcrumb" class="crumbs">
          {#each crumbs as crumb, i (i)}
            {#if i > 0}<span aria-hidden="true">/</span>{/if}
            {#if crumb.href && i < crumbs.length - 1}<a href={crumb.href}>{crumb.label}</a>
            {:else if crumb.onrename && renaming}<input
                class="rename"
                aria-label="Name"
                value={crumb.value ?? crumb.label}
                use:autofocus
                onblur={(e) => commit(crumb, e.currentTarget)}
                onkeydown={(e) => {
                  if (e.key === 'Enter') commit(crumb, e.currentTarget);
                  else if (e.key === 'Escape') renaming = false;
                }}
              />
            {:else if crumb.onrename}<h1 class="title">
                <span
                  class="current editable"
                  role="button"
                  tabindex="0"
                  aria-current="page"
                  aria-keyshortcuts="F2"
                  use:tooltip={'Double-click to rename'}
                  ondblclick={() => (renaming = true)}
                  onkeydown={(e) => {
                    if (e.key === 'F2') renaming = true;
                  }}
                >
                  {crumb.label}
                </span>
              </h1>
            {:else if i === crumbs.length - 1}<h1 class="title"><span class="current" aria-current="page">{crumb.label}</span></h1>
            {:else}<span class="current">{crumb.label}</span>{/if}
          {/each}
        </nav>
      {/if}
      {#if status}<div class="status">{@render status()}</div>{/if}
    </div>
    <div class="right">
      {#if actions}<div class="actions">{@render actions()}</div>
        <span class="sep" aria-hidden="true"></span>{/if}
      <button
        type="button"
        class="btn ghost icon"
        onclick={openCommandBar}
        aria-keyshortcuts="Control+K"
        aria-label="Search or run a command"
        use:tooltip={'Search or run a command (Ctrl K)'}
      >
        <Search size={15} />
      </button>
      <AccountMenu />
    </div>
  </header>
  {@render children()}
</div>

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
  }
  .title {
    display: flex;
    min-width: 0;
    font-size: 16px;
  }
  .rename {
    font: inherit;
    font-weight: 600;
    min-width: 240px;
  }
  .stretch {
    align-self: stretch;
    gap: 24px;
  }
  .head .tabs {
    align-self: stretch;
    align-items: stretch;
    border-bottom: 0;
  }
  .head .tabs a {
    display: flex;
    align-items: center;
    padding: 0;
    font-size: 14px;
  }
  .status {
    flex: none;
    font-size: 13px;
    color: var(--muted);
    white-space: nowrap;
  }
  .left,
  .right {
    display: flex;
    align-items: center;
    gap: 14px;
    min-width: 0;
  }
  .right {
    justify-content: flex-end;
  }
  .sep {
    width: 1px;
    height: 20px;
    background: var(--line);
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
