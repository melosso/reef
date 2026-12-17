<script lang="ts">
  import { ChevronsUpDown, LogOut, Monitor, Moon, Sun, User } from '@lucide/svelte';
  import { displayName, session } from '../lib/session.svelte';
  import { setTheme, theme, type ThemeChoice } from '../lib/theme.svelte';
  import { navigate } from '../lib/router.svelte';
  import { tooltip } from '../lib/tooltip';

  let { rail = false }: { rail?: boolean } = $props();

  let menu: HTMLElement;
  const initials = $derived(
    displayName()
      .split(/\s+/)
      .map((p) => p[0])
      .join('')
      .slice(0, 2)
      .toUpperCase(),
  );
  const THEMES: [ThemeChoice, string, typeof Sun][] = [
    ['system', 'System', Monitor],
    ['light', 'Light', Sun],
    ['dark', 'Dark', Moon],
  ];

  function go(path: string) {
    menu.hidePopover();
    navigate(path);
  }
</script>

<button type="button" class="account" class:rail popovertarget="account-menu" aria-label="Account menu">
  <span class="avatar" aria-hidden="true">{initials}</span>
  {#if !rail}<span class="name">{displayName()}</span><ChevronsUpDown size={14} strokeWidth={1.75} />{/if}
</button>
<div id="account-menu" popover bind:this={menu} class="menu">
  <div class="who">
    <strong>{displayName()}</strong>
    <span class="muted">{session.username} · {session.role}</span>
  </div>
  <button type="button" onclick={() => go('/account')}><User size={15} />Account settings</button>
  <div class="theme" role="radiogroup" aria-label="Theme">
    {#each THEMES as [value, label, Icon] (value)}
      <button
        type="button"
        role="radio"
        aria-checked={theme.choice === value}
        aria-label={label}
        use:tooltip={label}
        onclick={() => setTheme(value)}
      >
        <Icon size={15} />
      </button>
    {/each}
  </div>
  <button type="button" onclick={() => go('/logout')}><LogOut size={15} />Sign out</button>
</div>

<style>
  .account {
    display: flex;
    align-items: center;
    gap: 10px;
    width: 100%;
    margin-top: 8px;
    padding: 8px;
    border: 0;
    border-top: 1px solid var(--line);
    border-radius: 0;
    background: none;
    color: var(--soft);
    font-size: 14px;
    cursor: pointer;
    text-align: left;
  }
  .account:hover {
    color: var(--ink);
  }
  .account.rail {
    justify-content: center;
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
    width: 240px;
    padding: 6px;
    border: 1px solid var(--line-strong);
    border-radius: var(--radius);
    background: var(--surface);
    color: var(--ink);
    box-shadow: 0 8px 24px var(--shadow);
  }
  .who {
    display: flex;
    flex-direction: column;
    gap: 2px;
    padding: 8px 10px 10px;
    border-bottom: 1px solid var(--line);
    margin-bottom: 4px;
  }
  .who span {
    font-size: 12px;
  }
  .menu > button {
    display: flex;
    align-items: center;
    gap: 10px;
    width: 100%;
    padding: 8px 10px;
    border: 0;
    border-radius: var(--radius);
    background: none;
    cursor: pointer;
    text-align: left;
  }
  .menu > button:hover {
    background: var(--hover);
  }
  .theme {
    display: grid;
    grid-template-columns: repeat(3, 1fr);
    gap: 2px;
    margin: 4px 0;
    padding: 2px;
    border: 1px solid var(--line);
    border-radius: var(--radius);
  }
  .theme button {
    display: grid;
    place-items: center;
    height: 28px;
    border: 0;
    border-radius: var(--radius);
    background: none;
    color: var(--muted);
    cursor: pointer;
  }
  .theme button:hover {
    color: var(--ink);
  }
  .theme button[aria-checked='true'] {
    background: var(--hover);
    color: var(--ink);
  }
</style>
