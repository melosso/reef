import { fireEvent, render, screen } from '@testing-library/svelte';
import { afterEach, expect, it, vi } from 'vitest';
import { session } from '../src/lib/session.svelte';
import RequestView from '../src/workflow/RequestView.svelte';

const view = {
  receivedAt: '2026-12-26T08:00:00Z',
  contentType: 'application/json',
  size: 40,
  headers: { 'X-Shop': 'north' },
  query: {},
  format: 'Json',
  text: '{"email":"[hidden]"}',
  truncated: false,
  hasHidden: true,
  attempts: 1,
};

function answer(...bodies: unknown[]) {
  const fetch = vi.fn();
  for (const body of bodies) fetch.mockResolvedValueOnce(Response.json(body));
  vi.stubGlobal('fetch', fetch);
  return fetch;
}

afterEach(() => {
  session.role = '';
  vi.unstubAllGlobals();
});

it('lets an administrator reveal hidden values', async () => {
  session.role = 'Admin';
  const fetch = answer(view, { ...view, text: '{"email":"ada@example.com"}' });
  render(RequestView, { runId: 'r1' });
  await screen.findByText('{"email":"[hidden]"}');
  await fireEvent.click(screen.getByRole('button', { name: 'Show hidden values' }));
  await screen.findByText('{"email":"ada@example.com"}');
  expect(fetch.mock.lastCall?.[0]).toBe('/api/workflow-executions/r1/request?reveal=true');
  expect(screen.queryByRole('button', { name: 'Show hidden values' })).toBeNull();
});

it('offers no reveal or download to other users', async () => {
  session.role = 'User';
  answer(view);
  render(RequestView, { runId: 'r1' });
  await screen.findByText('north');
  expect(screen.queryByRole('button', { name: 'Show hidden values' })).toBeNull();
  expect(screen.queryByRole('button', { name: 'Download body' })).toBeNull();
});

it('explains an empty body', async () => {
  answer({ ...view, size: 0, format: 'Empty', text: null });
  render(RequestView, { runId: 'r1' });
  await screen.findByText('The request had no body.');
});
