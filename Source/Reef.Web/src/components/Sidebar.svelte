<script lang="ts">
  import { PanelLeftClose, PanelLeftOpen, SlidersHorizontal } from '@lucide/svelte';
  import { navItems } from '../lib/nav';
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
    return () => clearInterval(timer);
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
  const rail = $derived(width === 0 || (choice ? choice === 'rail' : canvas));

  function toggle() {
    choice = rail ? 'full' : 'rail';
    localStorage.setItem('reef_sidebar', choice);
  }
  const hint = (text: string) => (rail ? { text, placement: 'right' as const } : null);

  const active = (href: string) => route.path === href || route.path.startsWith(`${href}/`);
</script>

<aside class="side" class:rail>
  <a class="brand" href="/dashboard"><Logo /><span>Reef</span></a>
  <nav aria-label="Main">
    {#each navItems.filter((n) => n.href !== '/approvals' || approvals > 0 || active(n.href)) as item (item.href)}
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
  <div class="grow"></div>
  {#if width > 0}
    <button
      type="button"
      class="item"
      aria-label={rail ? 'Expand sidebar' : 'Collapse sidebar'}
      use:tooltip={hint('Expand sidebar')}
      onclick={toggle}
    >
      {#if rail}<PanelLeftOpen size={16} strokeWidth={1.75} />{:else}<PanelLeftClose size={16} strokeWidth={1.75} /><span class="label">
          Collapse
        </span>{/if}
    </button>
  {/if}
  {#if isAdmin()}
    <a href="/admin" aria-current={active('/admin') ? 'page' : undefined} aria-label="Admin" use:tooltip={hint('Admin')}>
      <SlidersHorizontal size={16} strokeWidth={1.75} /><span class="label">Admin</span>
    </a>
  {/if}
</aside>

<style>
  .side {
    width: 240px;
    flex: none;
    display: flex;
    flex-direction: column;
    gap: 2px;
    padding: 12px;
    background: var(--surface);
    border-right: 1px solid var(--line);
    overflow-y: auto;
  }
  .brand {
    display: flex;
    align-items: center;
    gap: 10px;
    padding: 8px 12px 18px;
    font-size: 16px;
    font-weight: 600;
    color: var(--ink);
    text-decoration: none;
  }
  nav,
  .recent {
    display: flex;
    flex-direction: column;
    gap: 2px;
  }
  a:not(.brand),
  .item {
    display: flex;
    align-items: center;
    gap: 12px;
    padding: 7px 12px;
    border-radius: var(--radius);
    color: var(--soft);
    text-decoration: none;
    font-size: 14px;
  }
  .item {
    width: 100%;
    text-align: left;
    border: 0;
    background: none;
    font: inherit;
    cursor: pointer;
  }
  a:not(.brand):hover,
  .item:hover {
    background: var(--hover);
    color: var(--ink);
  }
  a[aria-current='page'] {
    background: var(--accent-soft);
    color: var(--accent-ink);
    font-weight: 500;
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
  .grow {
    flex: 1;
    min-height: 16px;
  }
  .side.rail {
    width: 60px;
    padding: 12px 8px;
  }
  .rail .brand {
    padding: 8px 10px 18px;
  }
  .rail .brand span,
  .rail .label {
    display: none;
  }
  .rail a:not(.brand),
  .rail .item {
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
