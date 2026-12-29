import { fireEvent, render, screen } from '@testing-library/svelte';
import { afterEach, describe, expect, it, vi } from 'vitest';
import Sidebar from '../src/components/Sidebar.svelte';
import { recent, remember } from '../src/lib/recent.svelte';
import { forget } from '../src/lib/responseCache';
import { navigate } from '../src/lib/router.svelte';
import Workflows from '../src/pages/Workflows.svelte';

describe('sidebar', () => {
  afterEach(() => {
    forget();
    recent.items = [];
    recent.ready = false;
    localStorage.clear();
    vi.unstubAllGlobals();
  });

  it('removes stored links after a database reset using the overview request', async () => {
    await navigate('/workflows');
    remember({ id: 'old', name: 'Import human resource' });
    const fetch = vi.fn(async (url: string) => Response.json(url.startsWith('/api/workflow') ? [] : null));
    vi.stubGlobal('fetch', fetch);
    render(Sidebar);
    expect(screen.queryByText('Recent')).toBeNull();
    render(Workflows);

    await vi.waitFor(() => expect(localStorage.getItem('reef_recent_workflows')).toBe('[]'));
    expect(screen.queryByText('Recent')).toBeNull();
    expect(fetch.mock.calls.filter(([url]) => url === '/api/workflows')).toHaveLength(1);
  });

  it('preserves stored history when the workflow request fails', async () => {
    await navigate('/workflows');
    const kept = { id: 'live', name: 'Orders' };
    remember(kept);
    vi.stubGlobal('fetch', async (url: string) => {
      if (url === '/api/workflows') return new Response(null, { status: 500 });
      return Response.json(url === '/api/workflow-executions/latest' ? [] : null);
    });
    render(Workflows);

    await screen.findByText('Could not load workflows');
    expect(localStorage.getItem('reef_recent_workflows')).toBe(JSON.stringify([kept]));
  });

  it('keeps only existing recent workflows when opening another page directly', async () => {
    await navigate('/connections');
    const kept = { id: 'live', name: 'Orders', status: 'ok' } as const;
    remember(kept);
    remember({ id: 'old', name: 'Import human resource' });
    vi.stubGlobal('fetch', async (url: string) => Response.json(url === '/api/workflows' ? [kept] : { count: 0 }));
    render(Sidebar);

    expect((await screen.findByRole('link', { name: 'Orders' })).getAttribute('href')).toBe('/workflows/live');
    expect(screen.queryByRole('link', { name: 'Import human resource' })).toBeNull();
    expect(localStorage.getItem('reef_recent_workflows')).toBe(JSON.stringify([kept]));
  });

  it('hides recent workflows while collapsed', async () => {
    await navigate('/connections');
    const kept = { id: 'live', name: 'Orders', status: 'ok' } as const;
    remember(kept);
    vi.stubGlobal('fetch', async (url: string) => Response.json(url === '/api/workflows' ? [kept] : { count: 0 }));
    render(Sidebar);
    await screen.findByRole('link', { name: 'Orders' });

    await fireEvent.click(screen.getByRole('button', { name: 'Collapse sidebar' }));
    expect(screen.queryByRole('link', { name: 'Orders' })).toBeNull();

    await fireEvent.click(screen.getByRole('button', { name: 'Expand sidebar' }));
    expect(screen.getByRole('link', { name: 'Orders' })).toBeTruthy();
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

  it('marks only the open workflow until returning to overview', async () => {
    await navigate('/workflows/live');
    localStorage.setItem('reef_sidebar', 'full');
    const workflow = { id: 'live', name: 'Orders' };
    remember(workflow);
    vi.stubGlobal('fetch', async (url: string) => Response.json(url === '/api/workflows' ? [workflow] : []));
    render(Sidebar);

    expect(await screen.findByRole('link', { current: 'page' })).toBe(screen.getByRole('link', { name: 'Orders' }));

    await navigate('/workflows');
    expect(screen.getByRole('link', { current: 'page' })).toBe(screen.getByRole('link', { name: 'Overview' }));
  });

  it('marks overview on its tabs and always shows inbox with a count only when pending', async () => {
    await navigate('/connections/abc');
    let count = 0;
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => new Response(`{"count":${count}}`, { headers: { 'Content-Type': 'application/json' } })),
    );
    const first = render(Sidebar);
    await vi.waitFor(() => expect(screen.getByRole('link', { name: 'Overview' }).getAttribute('aria-current')).toBe('page'));
    expect(screen.getByRole('link', { name: 'Inbox' })).toBeTruthy();
    expect(screen.queryByLabelText(/pending/)).toBeNull();
    first.unmount();

    count = 2;
    render(Sidebar);
    expect((await screen.findByLabelText('4 pending')).textContent).toBe('4');

    count = 60;
    dispatchEvent(new Event('reef:approvals'));
    expect((await screen.findByLabelText('120 pending')).textContent).toBe('99+');
  });

  it('lists jobs in the sidebar for users and under admin for admins', async () => {
    const { session } = await import('../src/lib/session.svelte');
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
