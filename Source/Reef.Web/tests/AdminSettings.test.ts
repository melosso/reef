import { fireEvent, render, screen, waitFor } from '@testing-library/svelte';
import { afterEach, describe, expect, it, vi } from 'vitest';
import NotificationsTab from '../src/components/admin/NotificationsTab.svelte';
import EmailTemplatesTab from '../src/components/admin/EmailTemplatesTab.svelte';
import { pending, settle } from '../src/lib/confirm.svelte';
import { navigate, route } from '../src/lib/router.svelte';

function warnsBeforeUnload() {
  return !window.dispatchEvent(new Event('beforeunload', { cancelable: true }));
}

describe('admin settings', () => {
  afterEach(() => {
    settle(false);
    vi.restoreAllMocks();
    vi.unstubAllGlobals();
  });

  it('links to email setup when no email destinations are configured', async () => {
    vi.stubGlobal('fetch', async (url: string) => Response.json(url.startsWith('/api/destinations') ? [] : {}));
    render(NotificationsTab);
    const setup = await screen.findByRole('link', { name: 'Set up email' });
    expect(setup.getAttribute('href')).toBe('/destinations/new?from=notifications');
    expect(screen.queryByRole('combobox')).toBeNull();
    expect(warnsBeforeUnload()).toBe(false);
  });

  it('offers to enable a disabled email destination', async () => {
    vi.stubGlobal('fetch', async (url: string) =>
      Response.json(url.startsWith('/api/destinations') ? [{ type: 'Email', id: '1', name: 'Mail', isActive: false }] : {}),
    );
    render(NotificationsTab);
    expect((await screen.findByRole('link', { name: 'Manage destinations' })).getAttribute('href')).toBe('/destinations');
  });

  it('protects notification edits through cancelled navigation and failed saves, clearing on revert or save', async () => {
    await navigate('/admin/notifications');
    const save = vi
      .fn()
      .mockResolvedValueOnce(Response.json({ error: 'Could not save' }, { status: 400 }))
      .mockResolvedValueOnce(Response.json({}));
    vi.stubGlobal('fetch', async (url: string, init: RequestInit) => {
      if (init.method === 'POST') return save();
      return Response.json(
        url.startsWith('/api/destinations') ? [{ id: '1', type: 'Email', name: 'Mail', isActive: true }] : { destinationId: '1' },
      );
    });
    render(NotificationsTab);
    const toggle = await screen.findByRole('switch', { name: 'Send email notifications' });
    expect((screen.getByLabelText('Email destination') as HTMLSelectElement).value).toBe('1');
    await fireEvent.click(toggle);
    expect(warnsBeforeUnload()).toBe(true);
    const leaving = navigate('/admin/logs');
    expect(pending.request?.title).toBe('Leave without saving?');
    settle(false);
    await leaving;
    expect(route.path).toBe('/admin/notifications');
    await fireEvent.click(toggle);
    expect(warnsBeforeUnload()).toBe(false);
    await fireEvent.click(toggle);
    const submit = screen.getByRole('button', { name: 'Save settings' });
    await fireEvent.click(submit);
    await waitFor(() => expect(submit.getAttribute('aria-busy')).toBe('false'));
    expect(warnsBeforeUnload()).toBe(true);
    await fireEvent.click(submit);
    await waitFor(() => expect(warnsBeforeUnload()).toBe(false));
    await navigate('/admin/logs');
    expect(route.path).toBe('/admin/logs');
  });

  it('opens the rendered draft in an isolated tab and protects it when switching types', async () => {
    const doc = document.implementation.createHTMLDocument();
    const open = vi.spyOn(window, 'open').mockReturnValue({ document: doc, closed: false } as Window);
    const fetch = vi.fn(async (url: string, init: RequestInit) => {
      if (init.method === 'POST') return Response.json({ subject: 'Demo order', htmlBody: '<p>1250 rows</p>' });
      return Response.json({ templateType: url.split('/').pop(), subject: 'Original', htmlBody: '<p>{{ RowCount }} rows</p>' });
    });
    vi.stubGlobal('fetch', fetch);
    render(EmailTemplatesTab);
    await fireEvent.input(await screen.findByLabelText('Subject'), { target: { value: 'Draft' } });
    await fireEvent.click(screen.getByRole('button', { name: 'Preview' }));
    await waitFor(() => expect(doc.title).toBe('Demo order'));
    expect(open).toHaveBeenCalledWith('about:blank', '_blank');
    expect(doc.querySelector('iframe')?.getAttribute('sandbox')).toBe('');
    expect(doc.querySelector('iframe')?.srcdoc).toBe('<p>1250 rows</p>');
    const [url, init] = fetch.mock.calls.at(-1)!;
    expect(url).toBe('/api/admin/notification-templates/ProfileSuccess/preview');
    expect(JSON.parse(String(init.body)).subject).toBe('Draft');
    expect(warnsBeforeUnload()).toBe(true);
    const select = screen.getByRole('combobox') as HTMLSelectElement;
    await fireEvent.change(select, { target: { value: 'NewUser' } });
    expect(pending.request).toBeTruthy();
    settle(false);
    expect(select.value).toBe('ProfileSuccess');
    expect(screen.getByDisplayValue('Draft')).toBeTruthy();
    await fireEvent.change(select, { target: { value: 'NewUser' } });
    settle(true);
    await waitFor(() => expect(select.value).toBe('NewUser'));
    await screen.findByDisplayValue('Original');
    expect(warnsBeforeUnload()).toBe(false);
  });
});
