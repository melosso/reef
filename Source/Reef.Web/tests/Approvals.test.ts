import { fireEvent, render, screen } from '@testing-library/svelte';
import { afterEach, beforeAll, describe, expect, it, vi } from 'vitest';
import Approvals from '../src/pages/Approvals.svelte';
import { navigate, route } from '../src/lib/router.svelte';

const email = (n: number, status = 'Pending') => ({
  id: String(n),
  guid: `g${n}`,
  recipients: 'finance@example.com',
  subject: `Batch ${n}`,
  htmlBody: '<p>Hi</p>',
  status,
  createdAt: new Date().toISOString(),
});

let items = [email(1), email(2), email(3)];

const json = (body: unknown) => new Response(JSON.stringify(body), { headers: { 'content-type': 'application/json' } });

describe('approvals inbox', () => {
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
    await navigate('/approvals');
    render(Approvals);

    await fireEvent.click(await screen.findByText('Batch 1'));
    expect(route.query.get('open')).toBe('g1');

    await fireEvent.keyDown(screen.getByText('Batch 1').closest('button')!, { key: 'ArrowDown' });
    expect(route.query.get('open')).toBe('g2');

    await fireEvent.click(await screen.findByRole('button', { name: 'Approve and send' }));
    await fireEvent.submit(document.querySelector('dialog form')!);
    await vi.waitFor(() => expect(route.query.get('open')).toBe('g3'));
  });
});
