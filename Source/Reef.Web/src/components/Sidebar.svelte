<script lang="ts">
  import { onMount } from 'svelte';
  import { flip } from 'svelte/animate';
  import { quintOut } from 'svelte/easing';
  import { ArrowLeft, PanelLeftClose, PanelLeftOpen, Plus, Search, SlidersHorizontal } from '@lucide/svelte';
  import { openCommandBar } from '../lib/command.svelte';
  import { navigate, route } from '../lib/router.svelte';
  import AccountMenu from './AccountMenu.svelte';
  import { adminHref, adminSections } from '../lib/adminSections';
  import { jobsItem, navItems } from '../lib/nav';
  import { recent } from '../lib/recent.svelte';
  import { isRunning, refreshRuns, runs } from '../lib/runs.svelte';
  import { shownStatus } from '../lib/runOutcome';
  import { statusKind } from '../lib/status';
  import { listWorkflows } from '../lib/workflows';
  import { isAdmin } from '../lib/session.svelte';
  import { tooltip } from '../lib/tooltip';
  import StatusMark from './StatusMark.svelte';
  import Logo from './Logo.svelte';
  import { inboxCount } from '../lib/inboxCount';

  let approvals = $state(0);

  onMount(() => {
    recent.ready = recent.items.length === 0;
    if (recent.ready || route.path === '/workflows' || route.path.startsWith('/executions')) return;
    listWorkflows().catch(() => {});
  });

  async function poll() {
    approvals = await inboxCount().catch(() => approvals);
  }

  $effect(() => {
    poll();
    const timer = setInterval(poll, 60000);
    addEventListener('reef:approvals', poll);
    return () => {
      clearInterval(timer);
      removeEventListener('reef:approvals', poll);
    };
  });

  $effect(() => {
    const update = () => document.hidden || refreshRuns().catch(() => {});
    update();
    const timer = setInterval(update, 5000);
    return () => clearInterval(timer);
  });

  const recentKind = (id: string) => (isRunning(id) ? 'run' : runs.latest[id] && statusKind(shownStatus(runs.latest[id])));

  const narrow = window.matchMedia('(max-width: 1023px)');
  const still = window.matchMedia('(prefers-reduced-motion: reduce)');
  const medium = window.matchMedia('(max-width: 1199px)');
  let width = $state(narrow.matches ? 0 : medium.matches ? 1 : 2);
  $effect(() => {
    const update = () => (width = narrow.matches ? 0 : medium.matches ? 1 : 2);
    narrow.addEventListener('change', update);
    medium.addEventListener('change', update);
    return () => {
      narrow.removeEventListener('change', update);
      medium.removeEventListener('change', update);
    };
  });
  const canvas = $derived(/^\/workflows\/[^/]+$/.test(route.path));
  const saved = localStorage.getItem('reef_sidebar');
  let choice = $state(saved === 'rail' || saved === 'full' ? saved : null);
  const active = (href: string) => route.path === href || route.path.startsWith(`${href}/`);
  const settings = $derived(isAdmin() && ['/admin', '/jobs'].some(active));
  let peek = $state(false);
  let aside: HTMLElement;
  const overlay = $derived(width === 0 && peek && !settings);
  const rail = $derived(!settings && (width === 0 ? !peek : choice ? choice === 'rail' : canvas));

  $effect(() => {
    void route.path;
    peek = false;
  });

  function toggle() {
    if (width === 0) {
      peek = !peek;
      return;
    }
    choice = rail ? 'full' : 'rail';
    localStorage.setItem('reef_sidebar', choice);
  }

  function onkeydown(e: KeyboardEvent) {
    if (overlay && e.key === 'Escape') peek = false;
    if (settings || !(e.ctrlKey || e.metaKey) || e.key.toLowerCase() !== 'b' || e.shiftKey || e.altKey) return;
    const target = e.target as HTMLElement;
    if (['INPUT', 'TEXTAREA', 'SELECT'].includes(target.tagName) || target.isContentEditable) return;
    e.preventDefault();
    toggle();
  }
  const hint = (text: string) => (rail ? { text, placement: 'right' as const } : null);
</script>

<svelte:window {onkeydown} onpointerdown={(e) => overlay && !aside.contains(e.target as Node) && (peek = false)} />

<aside bind:this={aside} class={['side', { settings, rail, overlay, still: canvas }]}>
  {#if settings}
    <a class="back" href="/workflows"><ArrowLeft size={16} strokeWidth={1.75} /><span>Go back</span></a>
  {:else}
    <a class="brand" href="/workflows"><Logo /><span class="label">Reef</span></a>
    <div class="actions">
      <button
        type="button"
        aria-label="New workflow"
        {@attach tooltip(() => hint('New workflow'))}
        onclick={() => navigate('/workflows/new')}
      >
        <Plus size={16} strokeWidth={1.75} /><span class="label">New workflow</span>
      </button>
      <button
        type="button"
        aria-label="Search or run a command"
        aria-keyshortcuts="Control+K"
        {@attach tooltip(() => hint('Search (Ctrl K)'))}
        onclick={openCommandBar}
      >
        <Search size={16} strokeWidth={1.75} /><span class="label">Search</span><kbd class="label">Ctrl K</kbd>
      </button>
    </div>
  {/if}
  {#if settings}
    <nav aria-label="Admin sections">
      {#each adminSections as group (group.title)}
        <div class="group">
          <h2 class="sr">{group.title}</h2>
          {#each group.tabs as tab (tab.id)}
            <a
              href={adminHref(tab.id)}
              aria-current={(tab.id === 'jobs' ? active('/jobs') : route.path === adminHref(tab.id)) ? 'page' : undefined}
            >
              <tab.icon size={16} strokeWidth={1.75} />
              <span class="label">{tab.label}</span>
            </a>
          {/each}
        </div>
      {/each}
    </nav>
  {:else}
    <nav aria-label="Main">
      {#each [...navItems, ...(isAdmin() ? [] : [jobsItem])] as item (item.href)}
        <a
          href={item.href}
          aria-current={!canvas && item.paths.some(active) ? 'page' : undefined}
          aria-label={item.label}
          {@attach tooltip(() => hint(item.label))}
        >
          <item.icon size={16} strokeWidth={1.75} />
          <span class="label">{item.label}</span>
          {#if item.href === '/inbox' && approvals > 0}<span class="num count" aria-label="{approvals} pending">
              {approvals > 99 ? '99+' : approvals}
            </span>{/if}
        </a>
      {/each}
    </nav>
    {#if !rail && recent.ready && recent.items.length}
      <div class="recent">
        <h2>Recent</h2>
        {#each recent.items as item (item.id)}
          <a
            animate:flip={{ duration: still.matches ? 0 : 240, easing: quintOut }}
            href="/workflows/{item.id}"
            aria-current={route.path === `/workflows/${item.id}` ? 'page' : undefined}
          >
            <span class="mark"><StatusMark kind={recentKind(item.id) ?? item.status ?? 'idle'} /></span>
            <span class="label">{item.name}</span>
          </a>
        {/each}
      </div>
    {/if}
  {/if}
  <div class="grow"></div>
  {#if !settings}
    <button
      type="button"
      aria-label={rail ? 'Expand sidebar' : 'Collapse sidebar'}
      aria-expanded={!rail}
      aria-keyshortcuts="Control+B"
      {@attach tooltip(() => (rail ? hint('Expand sidebar (Ctrl B)') : 'Collapse sidebar (Ctrl B)'))}
      onclick={toggle}
    >
      {#if rail}<PanelLeftOpen size={16} strokeWidth={1.75} />{:else}<PanelLeftClose size={16} strokeWidth={1.75} />{/if}
      <span class="label">Collapse</span>
    </button>
  {/if}
  {#if isAdmin() && !settings}
    <a href="/admin" aria-current={active('/admin') ? 'page' : undefined} aria-label="Admin" {@attach tooltip(() => hint('Admin'))}>
      <SlidersHorizontal size={16} strokeWidth={1.75} /><span class="label">Preferences</span>
    </a>
  {/if}
  <AccountMenu {rail} />
</aside>

<style>
  .side {
    width: 248px;
    flex: none;
    display: flex;
    flex-direction: column;
    gap: 2px;
    padding: 12px;
    background: var(--side);
    border-right: 1px solid var(--line);
    overflow: hidden auto;
    transition:
      width 180ms cubic-bezier(0.2, 0, 0, 1),
      margin-right 180ms cubic-bezier(0.2, 0, 0, 1);
  }
  .side.rail {
    width: 64px;
  }
  .side.still {
    transition: none;
  }
  .side.overlay {
    position: relative;
    z-index: 20;
    margin-right: -184px;
    box-shadow: 0 8px 24px var(--shadow);
  }
  .brand {
    display: flex;
    align-items: center;
    gap: 10px;
    padding: 6px 9px;
    margin-bottom: 10px;
    font-size: 16px;
    font-weight: 600;
    color: var(--ink);
    text-decoration: none;
    white-space: nowrap;
    overflow: hidden;
  }
  nav,
  .actions,
  .recent {
    display: flex;
    flex-direction: column;
    gap: 2px;
  }
  .actions {
    margin-bottom: 12px;
  }
  a:not(.brand),
  .side > button,
  .actions button {
    position: relative;
    display: flex;
    align-items: center;
    gap: 12px;
    width: 100%;
    padding: 8px 12px;
    border: 0;
    border-radius: var(--radius);
    background: none;
    color: var(--soft);
    text-decoration: none;
    font: inherit;
    font-size: 14px;
    text-align: left;
    cursor: pointer;
    overflow: hidden;
  }
  a:not(.brand):hover,
  .side > button:hover,
  .actions button:hover {
    background: color-mix(in srgb, var(--ink) 6%, transparent);
    color: var(--ink);
  }
  :global(.side svg) {
    flex: none;
  }
  a[aria-current='page'] {
    background: color-mix(in srgb, var(--ink) 10%, transparent);
    color: var(--ink);
    font-weight: 500;
  }
  .back {
    color: var(--ink);
    font-weight: 600;
    margin-bottom: 8px;
  }
  .group {
    display: flex;
    flex-direction: column;
    gap: 2px;
    padding: 8px 0;
    border-top: 1px solid var(--line);
  }
  .recent {
    margin-top: 20px;
  }
  .recent h2 {
    font-size: 12px;
    font-weight: 500;
    color: var(--muted);
    padding: 0 12px 6px;
    white-space: nowrap;
  }
  .mark {
    width: 16px;
    flex: none;
    display: grid;
    place-items: center;
  }
  .recent a {
    font-size: 13px;
  }
  .label {
    flex: 1;
    min-width: 0;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
    transition: opacity 120ms;
  }
  kbd.label {
    flex: none;
    font: inherit;
    font-size: 12px;
    color: var(--muted);
  }
  .rail .label {
    opacity: 0;
  }
  .count {
    flex: none;
    font-size: 12px;
    color: var(--accent-ink);
  }
  .rail .count {
    position: absolute;
    top: 3px;
    left: 20px;
    font-size: 10px;
    line-height: 1;
  }
  .grow {
    flex: 1;
    min-height: 16px;
  }
  @media (max-width: 1023px) {
    .side.settings {
      width: 176px;
      padding-inline: 8px;
    }
    .settings a {
      gap: 8px;
      padding-inline: 8px;
    }
  }
  @media (prefers-reduced-motion: reduce) {
    .side,
    .label {
      transition: none;
    }
  }
</style>
