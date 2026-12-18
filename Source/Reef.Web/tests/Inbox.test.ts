import { fireEvent, render, screen } from '@testing-library/svelte';
import { afterEach, beforeAll, describe, expect, it, vi } from 'vitest';
import Inbox from '../src/pages/Inbox.svelte';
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

describe('inbox', () => {
  beforeAll(() => {
    HTMLDialogElement.prototype.showModal ??= function (this: HTMLDialogElement) {
      this.open = true;
    };
    HTMLDialogElement.prototype.close ??= function (this: HTMLDialogElement) {
      this.open = false;
    };
  });

  afterEach(() => vi.unstubAllGlobals());

  it('moves with arrow keys and opens the next email after approving', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async (url: string, init?: RequestInit) => {
        if (url.startsWith('/api/workflow-holds')) return json([]);
        const approve = url.match(/\/(g\d)\/approve$/);
        if (approve) {
          items = items.map((a) => (a.guid === approve[1] ? { ...a, status: 'Approved' } : a));
          return json({});
        }
        const preview = url.match(/\/(g\d)\/preview$/);
        if (preview) return json(items.find((a) => a.guid === preview[1]));
        if (init?.method === undefined || init.method === 'GET') return json({ data: items });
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
      if (url === '/api/workflow-holds') return json([hold]);
      if (url === '/api/workflow-holds/h1') return json({ hold, sample: { columns: [], items: [{ Id: 1 }], files: [], total: 1 } });
      if (url.endsWith('/approve')) return json({ id: 'r1', status: 'Success' });
      return json({ data: [] });
    });
    vi.stubGlobal('fetch', fetch);
    await navigate('/inbox');
    render(Inbox);

    await fireEvent.click(await screen.findByText('Check totals'));
    expect(await screen.findByText('Look at the sums')).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Stop' })).toBeNull();
    await fireEvent.click(await screen.findByRole('button', { name: 'Ship it' }));
    await vi.waitFor(() =>
      expect(fetch).toHaveBeenCalledWith('/api/workflow-holds/h1/approve', expect.objectContaining({ method: 'POST' })),
    );
  });
});
