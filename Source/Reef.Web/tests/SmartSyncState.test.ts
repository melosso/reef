import { fireEvent, render, screen, waitFor } from '@testing-library/svelte';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { api } from '../src/lib/api';
import { pending, settle } from '../src/lib/confirm.svelte';
import SmartSyncState from '../src/workflow/SmartSyncState.svelte';

const url = '/api/workflows/w1/nodes/sync/sync-state';
const row = (id: string) => ({ id, firstSeenAt: '2026-12-01 08:00:00', lastSeenAt: '2026-12-01 08:00:00' });

beforeEach(() => {
  const counts = [{ rows: 101 }, { rows: 99 }];
  vi.spyOn(api, 'get').mockImplementation(async (path: string) =>
    path.includes('/rows?')
      ? { data: [row('A1'), row('A2'), row('["NL","7"]')], totalCount: 3, page: 1, pageSize: 10, totalPages: 1 }
      : counts.length > 1
        ? counts.shift()
        : counts[0],
  );
  vi.spyOn(api, 'post').mockResolvedValue({ rows: 2 });
});

afterEach(() => {
  settle(false);
  vi.restoreAllMocks();
});

async function open() {
  render(SmartSyncState, { props: { workflowId: 'w1', nodeId: 'sync', refresh: null } });
  await screen.findByText('A1');
}

async function choose(action: string) {
  await open();
  await fireEvent.click(screen.getByRole('button', { name: 'More actions for synced rows' }));
  await fireEvent.click(await screen.findByText(action));
}

it('resets the selected rows after confirmation and refreshes the count', async () => {
  await open();
  await fireEvent.click(screen.getByLabelText(/^A1/));
  await fireEvent.click(screen.getByLabelText(/^NL, 7/));
  await fireEvent.click(screen.getByRole('button', { name: 'Reset 2 rows' }));
  await waitFor(() => expect(pending.request?.title).toBe('Reset 2 rows?'));
  expect(pending.request?.danger).toBe(true);
  const filter = { scope: 'ids', ids: ['A1', '["NL","7"]'] };
  expect(api.post).toHaveBeenCalledExactlyOnceWith(`${url}/match`, filter);
  settle(true);
  await screen.findByText('99');
  expect(api.post).toHaveBeenLastCalledWith(`${url}/reset`, filter);
  expect(screen.queryByRole('button', { name: /^Reset/ })).toBeNull();
});

it('resets a pasted list of ids', async () => {
  await choose('Reset by id list');
  await fireEvent.input(screen.getByLabelText('Ids'), { target: { value: 'A1\nA2' } });
  await fireEvent.click(screen.getByRole('button', { name: 'Reset rows' }));
  await waitFor(() => expect(api.post).toHaveBeenCalledWith(`${url}/match`, { scope: 'ids', ids: ['A1', 'A2'] }));
});

it('resets nothing when cancelled', async () => {
  await choose('Reset all rows');
  await waitFor(() => expect(pending.request).not.toBeNull());
  settle(false);
  await waitFor(() => expect(pending.request).toBeNull());
  expect(api.post).toHaveBeenCalledExactlyOnceWith(`${url}/match`, { scope: 'all' });
});

it('sends local dates as utc', async () => {
  await choose('Reset by first sync date');
  await fireEvent.input(screen.getByLabelText('From'), { target: { value: '2026-12-01T08:00' } });
  await fireEvent.click(screen.getByRole('button', { name: 'Reset rows' }));
  await waitFor(() =>
    expect(api.post).toHaveBeenCalledWith(`${url}/match`, { scope: 'dates', from: new Date('2026-12-01T08:00').toISOString(), to: null }),
  );
});
