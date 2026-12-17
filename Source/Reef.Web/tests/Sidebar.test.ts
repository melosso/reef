import { fireEvent, render, screen } from '@testing-library/svelte';
import { afterEach, describe, expect, it, vi } from 'vitest';
import Sidebar from '../src/components/Sidebar.svelte';

describe('sidebar', () => {
  afterEach(() => {
    localStorage.clear();
    vi.unstubAllGlobals();
  });

  it('collapses on any page and remembers the choice', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => new Response('{"count":0}', { headers: { 'Content-Type': 'application/json' } })),
    );
    const { container, unmount } = render(Sidebar);
    expect(container.querySelector('.side')?.classList.contains('rail')).toBe(false);

    await fireEvent.click(screen.getByRole('button', { name: 'Collapse sidebar' }));

    expect(container.querySelector('.side')?.classList.contains('rail')).toBe(true);
    unmount();
    const again = render(Sidebar);
    expect(again.container.querySelector('.side')?.classList.contains('rail')).toBe(true);
    expect(screen.getByRole('button', { name: 'Expand sidebar' })).toBeTruthy();
  });

  it('marks overview on its tabs and shows approvals only when pending', async () => {
    const { navigate } = await import('../src/lib/router.svelte');
    await navigate('/connections/abc');
    let count = 0;
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => new Response(`{"count":${count}}`, { headers: { 'Content-Type': 'application/json' } })),
    );
    const first = render(Sidebar);
    await vi.waitFor(() => expect(screen.getByRole('link', { name: 'Overview' }).getAttribute('aria-current')).toBe('page'));
    expect(screen.queryByRole('link', { name: 'Approvals' })).toBeNull();
    first.unmount();

    count = 2;
    render(Sidebar);
    await vi.waitFor(() => expect(screen.getByRole('link', { name: 'Approvals' })).toBeTruthy());
  });

  it('lists jobs in the sidebar for users and under admin for admins', async () => {
    const { session } = await import('../src/lib/session.svelte');
    const { navigate } = await import('../src/lib/router.svelte');
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => new Response('{"count":0}', { headers: { 'Content-Type': 'application/json' } })),
    );
    await navigate('/jobs');
    session.role = 'User';
    const user = render(Sidebar);
    expect(screen.getByRole('link', { name: 'Jobs' }).getAttribute('aria-current')).toBe('page');
    expect(screen.queryByRole('navigation', { name: 'Admin sections' })).toBeNull();
    user.unmount();

    session.role = 'Admin';
    render(Sidebar);
    expect(screen.getByRole('navigation', { name: 'Admin sections' })).toBeTruthy();
    session.role = '';
  });
});
