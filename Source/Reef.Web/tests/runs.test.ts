import { fireEvent, render, screen } from '@testing-library/svelte';
import { afterEach, expect, it, vi } from 'vitest';
import Sidebar from '../src/components/Sidebar.svelte';
import { recent, remember } from '../src/lib/recent.svelte';
import { forget } from '../src/lib/responseCache';
import { navigate } from '../src/lib/router.svelte';
import { runs } from '../src/lib/runs.svelte';
import Workflows from '../src/pages/Workflows.svelte';

afterEach(() => {
  forget();
  recent.items = [];
  recent.ready = false;
  runs.latest = {};
  runs.started = [];
  localStorage.clear();
  vi.unstubAllGlobals();
});

it('shows a run in progress on the list and in recent until it ends', async () => {
  await navigate('/workflows');
  remember({ id: 'w', name: 'Orders', status: 'ok' });
  let latest: object[] = [];
  let finish = () => {};
  vi.stubGlobal('fetch', async (url: string, init?: RequestInit) => {
    if (init?.method === 'POST') await new Promise<void>((resolve) => (finish = resolve));
    if (init?.method === 'POST') return Response.json({ id: 'r', workflowId: 'w', status: 'Success' });
    if (url === '/api/workflows') return Response.json([{ id: 'w', name: 'Orders', nodes: [], active: true }]);
    return Response.json(url === '/api/workflow-executions/latest' ? latest : null);
  });
  const sidebar = render(Sidebar);
  render(Workflows);
  await fireEvent.click(await screen.findByRole('button', { name: 'Run Orders' }));

  expect(await screen.findByText('Running')).toBeTruthy();
  expect(sidebar.container.querySelector('.recent .status.run')).toBeTruthy();

  latest = [{ id: 'r', workflowId: 'w', status: 'Failed', startedAt: '2026-12-20T09:00:00Z' }];
  finish();
  expect(await screen.findByText(/^Failed [^(]/)).toBeTruthy();
  expect(screen.queryByText('Running')).toBeNull();
  expect(sidebar.container.querySelector('.recent .status.err')).toBeTruthy();
});
