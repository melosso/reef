import { fireEvent, render, screen } from '@testing-library/svelte';
import { afterEach, expect, it, vi } from 'vitest';
import ApiKeysTab from '../src/components/admin/ApiKeysTab.svelte';

const daysAgo = (days: number) => new Date(Date.now() - days * 86400000).toISOString();
const key = (name: string, createdAt: string, lastUsedAt: string | null = null) => ({
  id: name,
  name,
  permissions: '{}',
  createdAt,
  lastUsedAt,
  isActive: true,
});

afterEach(() => vi.unstubAllGlobals());

it('marks keys without use for 7 days as stale', async () => {
  const keys = [
    key('new', daysAgo(1)),
    key('used', daysAgo(30), daysAgo(1)),
    key('idle', daysAgo(30), daysAgo(8)),
    key('never', daysAgo(8)),
  ];
  vi.stubGlobal('fetch', async () => Response.json(keys));
  render(ApiKeysTab);
  const status = async (name: string) => (await screen.findByText(name)).closest('tr')?.children[1].textContent?.trim();
  expect(await status('new')).toBe('Active');
  expect(await status('used')).toBe('Active');
  expect(await status('idle')).toBe('Stale');
  expect(await status('never')).toBe('Stale');
});

it('sends the local expiry time as UTC', async () => {
  HTMLDialogElement.prototype.showModal ??= function () {
    this.open = true;
  };
  let body: { expiresAt?: string } = {};
  vi.stubGlobal('fetch', async (_url: string, init: RequestInit = {}) => {
    if (init.method !== 'POST') return Response.json([]);
    body = JSON.parse(String(init.body));
    return Response.json({ apiKey: 'rf_new' });
  });
  render(ApiKeysTab);
  await fireEvent.click(await screen.findByRole('button', { name: 'New API key' }));
  await fireEvent.input(screen.getByLabelText('Expires'), { target: { value: '2030-06-01T10:00' } });
  await fireEvent.submit(screen.getByLabelText('Expires').closest('form')!);
  expect(await screen.findByText('rf_new')).toBeTruthy();
  expect(body.expiresAt).toBe(new Date('2030-06-01T10:00').toISOString());
});

it('keeps a new key on Escape and marks the field the server refused', async () => {
  const bodies: { permissions: string }[] = [];
  vi.stubGlobal('fetch', async (_url: string, init: RequestInit = {}) => {
    if (init.method !== 'POST') return Response.json([]);
    bodies.push(JSON.parse(String(init.body)));
    return bodies.length === 1
      ? Response.json({ error: 'Name taken', errors: [{ field: 'Name', message: 'Name taken' }] }, { status: 400 })
      : Response.json({ apiKey: 'rf_new' });
  });
  render(ApiKeysTab);
  await fireEvent.click(await screen.findByRole('button', { name: 'New API key' }));
  const name = screen.getByLabelText('Name');
  await fireEvent.submit(name.closest('form')!);
  await vi.waitFor(() => expect(name.getAttribute('aria-invalid')).toBe('true'));

  await fireEvent.click(screen.getByRole('switch', { name: 'Change data and run workflows' }));
  await fireEvent.submit(name.closest('form')!);
  const dialog = (await screen.findByText('rf_new')).closest('dialog')!;
  expect(JSON.parse(bodies[1].permissions)).toEqual({ read: true, write: true });
  expect(dialog.getAttribute('closedby')).toBe('none');
  await fireEvent(dialog, new Event('cancel', { cancelable: true }));
  expect(screen.getByText('rf_new')).toBeTruthy();
  expect(dialog.open).toBe(true);
});
