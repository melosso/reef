import { fireEvent, render, screen } from '@testing-library/svelte';
import { afterEach, beforeAll, describe, expect, it, vi } from 'vitest';
import Inbox from '../src/pages/Inbox.svelte';
import { forget } from '../src/lib/responseCache';
import { navigate, route } from '../src/lib/router.svelte';

const email = (n: number, status = 'Pending') => ({
  id: String(n),
  guid: `g${n}`,
  recipients: 'finance@example.com',
  subject: `Batch ${n}`,
  htmlBody: '<p>Hi</p>',
  status,
  createdAt: new Date(Date.now() - n * 60000).toISOString(),
});

let items = [email(1), email(2), email(3)];

const json = (body: unknown) => new Response(JSON.stringify(body), { headers: { 'content-type': 'application/json' } });

const page = (data: unknown[], history = 0, number = 1, pageSize = 25) => ({
  data,
  counts: { pending: history ? 0 : data.length, approved: 0, history },
  page: number,
  pageSize,
  totalPages: Math.ceil(history / pageSize) || 1,
});

const entry = (n: number) => ({
  guid: `g${n}`,
  kind: 'email',
  title: `Batch ${n}`,
  from: 'Orders',
  at: email(n).createdAt,
  status: 'Pending',
  attachments: false,
});

describe('inbox', () => {
  beforeAll(() => {
    HTMLDialogElement.prototype.showModal ??= function (this: HTMLDialogElement) {
      this.open = true;
    };
    HTMLDialogElement.prototype.close ??= function (this: HTMLDialogElement) {
      this.open = false;
    };
  });

  afterEach(() => {
    forget();
    vi.unstubAllGlobals();
  });

  it('keeps counts unknown when the inbox endpoint is missing and recovers on retry', async () => {
    const fetch = vi
      .fn()
      .mockResolvedValueOnce(new Response('Not found', { status: 404 }))
      .mockResolvedValueOnce(json(page([entry(1)])));
    vi.stubGlobal('fetch', fetch);
    await navigate('/inbox');
    render(Inbox);
    const retry = await screen.findByRole('button', { name: 'Retry loading inbox' });
    expect(screen.queryByRole('tab', { name: 'Pending 0' })).toBeNull();
    await fireEvent.click(retry);
    await screen.findByText('Batch 1');
    expect(screen.getByRole('tab', { name: 'Pending 1' })).toBeTruthy();
  });

  it('remembers the list width independently and resets it on double-click', async () => {
    vi.stubGlobal('fetch', async () => json(page([entry(1)])));
    await navigate('/inbox');
    const first = render(Inbox);
    await screen.findByText('Select an item to review it.');
    const grip = screen.getByRole('button', { name: 'Resize inbox list' });
    vi.spyOn(grip.parentElement!, 'offsetWidth', 'get').mockReturnValue(360);
    vi.spyOn(grip.parentElement!.parentElement!, 'clientWidth', 'get').mockReturnValue(1000);
    await fireEvent.keyDown(grip, { key: 'ArrowRight' });
    expect(localStorage.getItem('reef.inboxWidth')).toBe('384');
    expect(localStorage.getItem('reef.inspectorWidth')).toBeNull();

    first.unmount();
    const second = render(Inbox);
    const inbox = second.container.querySelector<HTMLElement>('.inbox')!;
    expect(inbox.style.getPropertyValue('--list-width')).toBe('384px');
    await fireEvent.dblClick(screen.getByRole('button', { name: 'Resize inbox list' }));
    expect(inbox.style.getPropertyValue('--list-width')).toBe('');
    expect(localStorage.getItem('reef.inboxWidth')).toBeNull();
  });

  it('caps the history badge and jumps to a distant page without loading earlier pages', async () => {
    const fetch = vi.fn(async (url: string) => {
      const params = new URL(url, location.origin).searchParams;
      const number = Number(params.get('page'));
      const size = Number(params.get('pageSize'));
      return json(page([{ ...entry(number), status: 'Sent' }], 503952, number, size));
    });
    vi.stubGlobal('fetch', fetch);
    await navigate('/inbox/history');
    render(Inbox);
    await screen.findByText('Batch 1');
    expect(screen.getByRole('tab', { name: 'History 999+' })).toBeTruthy();
    expect(screen.getByText('503,952')).toBeTruthy();
    await fireEvent.change(screen.getByLabelText('Page number'), { target: { value: '20159' } });
    await screen.findByText('Batch 20159');
    expect(screen.getByRole('button', { name: 'Next page' }).hasAttribute('disabled')).toBe(true);
    await fireEvent.change(screen.getByLabelText('Rows per page'), { target: { value: '100' } });
    await screen.findByText('Batch 1');
    expect(fetch.mock.calls.map(([url]) => url)).toEqual([
      '/api/inbox?tab=history&page=1&pageSize=25',
      '/api/inbox?tab=history&page=20159&pageSize=25',
      '/api/inbox?tab=history&page=1&pageSize=100',
    ]);
  });

  it('moves with arrow keys and opens the next email after approving', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async (url: string, init?: RequestInit) => {
        const approve = url.match(/\/(g\d)\/approve$/);
        if (approve) {
          items = items.map((a) => (a.guid === approve[1] ? { ...a, status: 'Approved' } : a));
          return json({});
        }
        const preview = url.match(/\/(g\d)\/preview$/);
        if (preview) return json(items.find((a) => a.guid === preview[1]));
        if (init?.method === undefined || init.method === 'GET')
          return json(page(items.filter((a) => a.status === 'Pending').map((a) => entry(Number(a.id)))));
        return json({});
      }),
    );
    await navigate('/inbox');
    render(Inbox);

    await fireEvent.click(await screen.findByText('Batch 1'));
    expect(route.query.get('open')).toBe('g1');

    await fireEvent.keyDown(screen.getByText('Batch 1').closest('button')!, { key: 'ArrowDown' });
    expect(route.query.get('open')).toBe('g2');

    await fireEvent.click(await screen.findByRole('button', { name: 'Approve and send' }));
    await fireEvent.submit(document.querySelector('dialog form')!);
    await vi.waitFor(() => expect(route.query.get('open')).toBe('g3'));
  });

  it('resumes a paused workflow run when its step is approved', async () => {
    const hold = {
      guid: 'h1',
      workflowExecutionId: 'r1',
      workflowId: 'w1',
      workflowName: 'Orders',
      nodeId: 'gate',
      stepName: 'Gate',
      rowCount: 2,
      request: {
        title: 'Check totals',
        message: 'Look at the sums',
        approveLabel: 'Ship it',
        rejectLabel: 'Stop',
        allowReject: false,
        hideRows: false,
        approverRoles: [],
      },
      status: 'Pending',
      createdAt: new Date().toISOString(),
    };
    const fetch = vi.fn(async (url: string) => {
      if (url.startsWith('/api/inbox?')) return json(page([{ ...entry(1), kind: 'step', guid: 'h1', title: hold.request.title }]));
      if (url === '/api/workflow-holds/h1') return json({ hold, sample: { columns: [], items: [{ Id: 1 }], files: [], total: 1 } });
      if (url.endsWith('/approve')) return json({ id: 'r1', status: 'Success' });
      return json({ data: [] });
    });
    vi.stubGlobal('fetch', fetch);
    await navigate('/inbox');
    render(Inbox);

    const title = await screen.findByText('Check totals');
    expect(title.closest('li')!.firstElementChild).toBe(title.closest('button'));
    expect(screen.getByRole('heading', { name: 'It’s empty over here.' })).toBeTruthy();
    await fireEvent.click(title);
    expect(await screen.findByText('Look at the sums')).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Stop' })).toBeNull();
    await fireEvent.click(await screen.findByRole('button', { name: 'Ship it' }));
    await vi.waitFor(() =>
      expect(fetch).toHaveBeenCalledWith('/api/workflow-holds/h1/approve', expect.objectContaining({ method: 'POST' })),
    );
  });
});
