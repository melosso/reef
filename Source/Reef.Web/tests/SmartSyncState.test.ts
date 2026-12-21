import { fireEvent, render, screen, waitFor } from '@testing-library/svelte';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { api } from '../src/lib/api';
import { pending, settle } from '../src/lib/confirm.svelte';
import SmartSyncState from '../src/workflow/SmartSyncState.svelte';

const url = '/api/workflows/w1/nodes/sync/sync-state';

beforeEach(() => {
  vi.spyOn(api, 'get').mockResolvedValueOnce({ rows: 101 }).mockResolvedValue({ rows: 99 });
  vi.spyOn(api, 'post').mockResolvedValue({ rows: 2 });
});

afterEach(() => {
  settle(false);
  vi.restoreAllMocks();
});

async function pick(scope: string) {
  render(SmartSyncState, { props: { workflowId: 'w1', nodeId: 'sync', refresh: null } });
  await screen.findByText('101');
  await fireEvent.change(screen.getByLabelText('Rows to reset'), { target: { value: scope } });
}

it('resets the entered ids after confirmation and refreshes the count', async () => {
  await pick('ids');
  await fireEvent.input(screen.getByLabelText('Ids'), { target: { value: 'A1\nA2' } });
  await fireEvent.click(screen.getByRole('button', { name: 'Reset' }));
  await waitFor(() => expect(pending.request?.title).toBe('Reset 2 rows?'));
  expect(pending.request?.danger).toBe(true);
  expect(api.post).toHaveBeenCalledExactlyOnceWith(`${url}/match`, { scope: 'ids', ids: ['A1', 'A2'] });
  settle(true);
  await screen.findByText('99');
  expect(api.post).toHaveBeenLastCalledWith(`${url}/reset`, { scope: 'ids', ids: ['A1', 'A2'] });
});

it('resets nothing when cancelled', async () => {
  await pick('all');
  await fireEvent.click(screen.getByRole('button', { name: 'Reset' }));
  await waitFor(() => expect(pending.request).not.toBeNull());
  settle(false);
  await waitFor(() => expect(screen.getByRole('button', { name: 'Reset' }).getAttribute('aria-busy')).toBe('false'));
  expect(api.post).toHaveBeenCalledTimes(1);
});

it('sends local dates as utc', async () => {
  await pick('dates');
  await fireEvent.input(screen.getByLabelText('From'), { target: { value: '2026-12-01T08:00' } });
  await fireEvent.click(screen.getByRole('button', { name: 'Reset' }));
  await waitFor(() =>
    expect(api.post).toHaveBeenCalledWith(`${url}/match`, { scope: 'dates', from: new Date('2026-12-01T08:00').toISOString(), to: null }),
  );
});
