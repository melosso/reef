<script lang="ts">
  import { ArrowLeft, PanelLeftClose, PanelLeftOpen, Plus, Search, SlidersHorizontal } from '@lucide/svelte';
  import { openCommandBar } from '../lib/command.svelte';
  import { navigate } from '../lib/router.svelte';
  import AccountMenu from './AccountMenu.svelte';
  import { adminHref, adminSections } from '../lib/adminSections';
  import { jobsItem, navItems } from '../lib/nav';
  import { route } from '../lib/router.svelte';
  import { recent } from '../lib/recent.svelte';
  import { isAdmin } from '../lib/session.svelte';
  import { api } from '../lib/api';
  import { tooltip } from '../lib/tooltip';
  import StatusMark from './StatusMark.svelte';
  import Logo from './Logo.svelte';

  let approvals = $state(0);

  async function poll() {
    approvals = await api
      .get<{ count: number }>('/api/email-approvals/count')
      .then((r) => r?.count ?? 0)
      .catch(() => 0);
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

  const narrow = window.matchMedia('(max-width: 1023px)');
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
  const rail = $derived(!settings && (width === 0 || (choice ? choice === 'rail' : canvas)));

  function toggle() {
    choice = rail ? 'full' : 'rail';
    localStorage.setItem('reef_sidebar', choice);
  }
  const hint = (text: string) => (rail ? { text, placement: 'right' as const } : null);
</script>

<aside class="side" class:rail>
  {#if settings}
    <a class="back" href="/workflows"><ArrowLeft size={16} strokeWidth={1.75} /><span>Admin</span></a>
  {:else}
    <div class="top">
      <a class="brand" href="/workflows"><Logo /><span>Reef</span></a>
      <button type="button" class="tool" aria-label="New workflow" use:tooltip={'New workflow'} onclick={() => navigate('/workflows/new')}>
        <Plus size={16} strokeWidth={1.75} />
      </button>
      <button
        type="button"
        class="tool"
        aria-label="Search or run a command"
        aria-keyshortcuts="Control+K"
        use:tooltip={'Search or run a command (Ctrl K)'}
        onclick={openCommandBar}
      >
        <Search size={16} strokeWidth={1.75} />
      </button>
      {#if width > 0}
        <button
          type="button"
          class="tool"
          aria-label={rail ? 'Expand sidebar' : 'Collapse sidebar'}
          use:tooltip={rail ? 'Expand sidebar' : 'Collapse sidebar'}
          onclick={toggle}
        >
          {#if rail}<PanelLeftOpen size={16} strokeWidth={1.75} />{:else}<PanelLeftClose size={16} strokeWidth={1.75} />{/if}
        </button>
      {/if}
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
      {#each [...navItems, ...(isAdmin() ? [] : [jobsItem])].filter((n) => n.href !== '/approvals' || approvals > 0 || active(n.href)) as item (item.href)}
        <a
          href={item.href}
          aria-current={item.paths.some(active) ? 'page' : undefined}
          aria-label={item.label}
          use:tooltip={hint(item.label)}
        >
          <item.icon size={16} strokeWidth={1.75} />
          <span class="label">{item.label}</span>
          {#if item.href === '/approvals' && approvals > 0}<span class="num count" aria-label="{approvals} pending">{approvals}</span>{/if}
        </a>
      {/each}
    </nav>
    {#if recent.items.length && !rail}
      <div class="recent">
        <h2>Recent</h2>
        {#each recent.items as item (item.id)}
          <a href="/workflows/{item.id}" aria-current={route.path === `/workflows/${item.id}` ? 'page' : undefined}>
            <StatusMark kind={item.status ?? 'idle'} />
            <span class="label">{item.name}</span>
          </a>
        {/each}
      </div>
    {/if}
  {/if}
  <div class="grow"></div>
  {#if isAdmin() && !settings}
    <a href="/admin" aria-current={active('/admin') ? 'page' : undefined} aria-label="Admin" use:tooltip={hint('Admin')}>
      <SlidersHorizontal size={16} strokeWidth={1.75} /><span class="label">Admin</span>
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
    overflow-y: auto;
  }
  .top {
    display: flex;
    align-items: center;
    gap: 2px;
    margin-bottom: 14px;
  }
  .brand {
    display: flex;
    align-items: center;
    gap: 10px;
    padding: 6px 8px;
    margin-right: auto;
    font-size: 16px;
    font-weight: 600;
    color: var(--ink);
    text-decoration: none;
  }
  .tool {
    width: 30px;
    height: 30px;
    display: grid;
    place-items: center;
    border: 0;
    border-radius: var(--radius);
    background: none;
    color: var(--soft);
    cursor: pointer;
  }
  .tool:hover {
    background: color-mix(in srgb, var(--ink) 6%, transparent);
    color: var(--ink);
  }
  nav,
  .recent {
    display: flex;
    flex-direction: column;
    gap: 2px;
  }
  a:not(.brand) {
    display: flex;
    align-items: center;
    gap: 12px;
    padding: 8px 12px;
    border-radius: var(--radius);
    color: var(--soft);
    text-decoration: none;
    font-size: 14px;
  }
  a:not(.brand):hover {
    background: color-mix(in srgb, var(--ink) 6%, transparent);
    color: var(--ink);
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
  }
  .count {
    color: var(--accent-ink);
  }
  .grow {
    flex: 1;
    min-height: 16px;
  }
  .side.rail {
    width: 60px;
    padding: 12px 8px;
  }
  .rail .top {
    flex-direction: column;
    gap: 4px;
  }
  .rail .brand {
    margin: 0 0 6px;
  }
  .rail .brand span,
  .rail .label {
    display: none;
  }
  .rail a:not(.brand) {
    justify-content: center;
    padding: 9px 0;
    position: relative;
  }
  .rail .count {
    position: absolute;
    top: 2px;
    right: 4px;
    font-size: 11px;
  }
</style>
