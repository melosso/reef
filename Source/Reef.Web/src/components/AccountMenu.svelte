<script lang="ts">
  import { ChevronsUpDown, CircleQuestionMark, CircleUser, LogOut, Megaphone } from '@lucide/svelte';
  import { api } from '../lib/api';
  import { navigate } from '../lib/router.svelte';
  import { displayName, session } from '../lib/session.svelte';
  import type { AccountProfile } from '../models/AccountProfile';

  let { rail = false }: { rail?: boolean } = $props();

  const REPOSITORY = 'https://github.com/melosso/reef';

  let menu: HTMLElement;
  let email = $state('');
  const initials = $derived(
    displayName()
      .split(/\s+/)
      .map((p) => p[0])
      .join('')
      .slice(0, 2)
      .toUpperCase(),
  );

  function go(path: string) {
    menu.hidePopover();
    navigate(path);
  }

  async function ontoggle(e: ToggleEvent) {
    if (e.newState !== 'open') return;
    const profile = await api.get<AccountProfile>('/api/account/profile').catch(() => null);
    if (profile) email = profile.email ?? '';
  }
</script>

<button type="button" class={['account', { rail }]} popovertarget="account-menu" aria-label="Account menu">
  <span class="avatar" aria-hidden="true">{initials}</span>
  {#if !rail}
    <span class="name">{displayName()}</span><ChevronsUpDown size={14} strokeWidth={1.75} />
  {/if}
</button>
<div id="account-menu" popover bind:this={menu} class="menu" {ontoggle}>
  <div class="who">
    <span class="avatar" aria-hidden="true">{initials}</span>
    <div>
      <strong>{displayName()}</strong>
      <span class="muted">{email || session.username}</span>
    </div>
  </div>
  <hr />
  <button type="button" class="item" onclick={() => go('/account')}><CircleUser size={16} />Personal settings</button>
  <a class="item" href="{REPOSITORY}/releases" target="_blank" rel="noreferrer" onclick={() => menu.hidePopover()}>
    <Megaphone size={16} />What's new
  </a>
  <a class="item" href="https://melosso.github.io/reef/guide/getting-started/" target="_blank" rel="noreferrer" onclick={() => menu.hidePopover()}>
    <CircleQuestionMark size={16} />Help
  </a>
  <hr />
  <button type="button" class="item" onclick={() => go('/logout')}><LogOut size={16} />Sign out</button>
</div>

<style>
  .account {
    display: flex;
    align-items: center;
    gap: 10px;
    width: 100%;
    margin-top: 8px;
    padding: 14px 7px 4px;
    border: 0;
    border-top: 1px solid var(--line);
    border-radius: 0;
    background: none;
    color: var(--soft);
    font-size: 14px;
    cursor: pointer;
    text-align: left;
    overflow: hidden;
    white-space: nowrap;
  }
  .account:hover {
    color: var(--ink);
  }
  .avatar {
    width: 26px;
    height: 26px;
    flex: none;
    display: grid;
    place-items: center;
    border-radius: 50%;
    background: var(--accent-soft);
    color: var(--accent-ink);
    font-size: 11px;
    font-weight: 600;
  }
  .name {
    flex: 1;
    min-width: 0;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }
  .menu {
    position: fixed;
    inset: auto auto 60px 12px;
    margin: 0;
    width: 264px;
    padding: 6px;
    border: 1px solid var(--line-strong);
    border-radius: var(--radius);
    background: var(--surface);
    color: var(--ink);
    box-shadow: 0 8px 24px var(--shadow);
  }
  .who {
    display: flex;
    align-items: center;
    gap: 10px;
    padding: 6px 10px;
  }
  .who div {
    min-width: 0;
  }
  .who :is(strong, .muted) {
    display: block;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }
  .who strong {
    font-size: 14px;
    font-weight: 500;
  }
  .who .muted {
    font-size: 12px;
  }
  hr {
    margin: 6px -6px;
    border: 0;
    border-top: 1px solid var(--line);
  }
  .item {
    display: flex;
    align-items: center;
    gap: 10px;
    width: 100%;
    padding: 8px 10px;
    border: 0;
    border-radius: var(--radius);
    background: none;
    color: inherit;
    font-size: 14px;
    text-align: left;
    text-decoration: none;
    cursor: pointer;
  }
  .item:hover {
    background: var(--hover);
  }
</style>
