import { fireEvent, render, screen, within } from '@testing-library/svelte';
import { afterEach, expect, it, vi } from 'vitest';
import Workflows from '../src/pages/Workflows.svelte';
import { forget } from '../src/lib/responseCache';
import { navigate } from '../src/lib/router.svelte';
import { pending, settle } from '../src/lib/confirm.svelte';

afterEach(() => {
  forget();
  vi.unstubAllGlobals();
});

it('keeps selection controls out of the header and selects only the filtered page', async () => {
  await navigate('/workflows');
  const workflows = ['Orders', 'Mail orders', 'Backup'].map((name) => ({ id: name, name, nodes: [], active: false }));
  vi.stubGlobal('fetch', async (url: string) => {
    if (url === '/api/workflows') return Response.json(workflows);
    if (url === '/api/workflow-executions/latest') return Response.json([]);
    return Response.json(null);
  });
  render(Workflows);

  await screen.findByText('Backup');
  expect(document.querySelector('table canvas')).toBeNull();
  const header = screen.getByRole('columnheader', { name: 'Select' });
  expect(within(header).queryByRole('checkbox')).toBeNull();
  const search = screen.getByRole('searchbox', { name: 'Search workflows' });
  await fireEvent.input(search, { target: { value: 'orders' } });
  await fireEvent.click(screen.getByRole('checkbox', { name: 'Select Orders' }));
  await fireEvent.click(screen.getByRole('button', { name: 'Select page' }));
  await fireEvent.input(search, { target: { value: '' } });
  expect(screen.getAllByRole('checkbox', { checked: true })).toHaveLength(2);
  expect(screen.getByRole('checkbox', { name: 'Select Backup', checked: false })).toBeTruthy();
  await fireEvent.click(screen.getByRole('button', { name: 'Clear selection' }));
  expect(screen.queryAllByRole('checkbox', { checked: true })).toHaveLength(0);
  expect(screen.queryByRole('button', { name: 'Delete' })).toBeNull();
});

it('offers only the turn on and off actions that fit the selection and marks failed and inactive rows', async () => {
  await navigate('/workflows');
  const workflows = [
    { id: 'live', name: 'Orders', nodes: [], active: true },
    { id: 'draft', name: 'Backup', nodes: [], active: false, version: 7 },
  ];
  const saved: [string, string][] = [];
  vi.stubGlobal('fetch', async (url: string, init?: RequestInit) => {
    if (init?.method === 'PUT') saved.push([url, init.body as string]);
    if (url === '/api/workflows') return Response.json(workflows);
    if (url === '/api/workflow-executions/latest')
      return Response.json([{ id: 'run', workflowId: 'draft', status: 'Failed', startedAt: '2026-12-20T09:00:00Z' }]);
    return Response.json(null);
  });
  render(Workflows);

  const draft = (await screen.findByText('Backup')).closest('tr')!;
  const live = screen.getByText('Orders').closest('tr')!;
  await vi.waitFor(() => expect(draft.className).toMatch(/failed.*inactive/));
  expect(live.className).not.toMatch(/failed|inactive/);

  await fireEvent.click(screen.getByRole('checkbox', { name: 'Select Orders' }));
  expect(screen.getByRole('button', { name: 'Turn off' })).toBeTruthy();
  expect(screen.queryByRole('button', { name: 'Turn on' })).toBeNull();

  await fireEvent.click(screen.getByRole('checkbox', { name: 'Select Orders' }));
  await fireEvent.click(screen.getByRole('checkbox', { name: 'Select Backup' }));
  expect(screen.queryByRole('button', { name: 'Turn off' })).toBeNull();
  await fireEvent.click(screen.getByRole('button', { name: 'Turn on' }));
  await vi.waitFor(() => expect(saved).toEqual([['/api/workflows/draft/active', '{"active":true,"version":7}']]));
});

it('sorts by any column, keeps empty values last and remembers the order', async () => {
  localStorage.clear();
  await navigate('/workflows');
  const step = { id: 's', type: 'manual', x: 0, y: 0, config: {} };
  const workflows = [
    { id: 'a', name: 'Orders', nodes: [step, step], active: true, updatedAt: null },
    { id: 'b', name: 'Backup', nodes: [step], active: true, updatedAt: '2026-12-20T09:00:00Z' },
    { id: 'c', name: 'Mail', nodes: [step, step, step], active: true, updatedAt: '2026-12-19T09:00:00Z' },
  ];
  vi.stubGlobal('fetch', async (url: string) =>
    Response.json(url === '/api/workflows' ? workflows : url === '/api/workflow-executions/latest' ? [] : null),
  );
  const names = (root: HTMLElement) => [...root.querySelectorAll('td.strong')].map((cell) => cell.textContent);
  const first = render(Workflows);
  await screen.findByText('Mail');

  await fireEvent.click(screen.getByRole('button', { name: 'Updated' }));
  expect(names(first.container)).toEqual(['Mail', 'Backup', 'Orders']);
  await fireEvent.click(screen.getByRole('button', { name: 'Updated' }));
  expect(names(first.container)).toEqual(['Backup', 'Mail', 'Orders']);
  expect(screen.getByRole('columnheader', { name: 'Updated' }).getAttribute('aria-sort')).toBe('descending');
  first.unmount();

  const again = render(Workflows);
  await screen.findByText('Mail');
  expect(names(again.container)).toEqual(['Backup', 'Mail', 'Orders']);
  await fireEvent.click(screen.getByRole('button', { name: 'Updated' }));
  expect(names(again.container)).toEqual(['Orders', 'Backup', 'Mail']);
  localStorage.clear();
});

it('reserves the decorative background for a genuinely empty workflow list', async () => {
  await navigate('/workflows');
  vi.stubGlobal('fetch', async (url: string) =>
    Response.json(url === '/api/workflows' || url === '/api/workflow-executions/latest' ? [] : null),
  );
  const { container } = render(Workflows);

  await screen.findByText('No workflows');
  expect(container.querySelector('canvas[aria-hidden="true"]')).toBeTruthy();
  expect(within(screen.getByRole('table')).getByRole('button', { name: 'New workflow' })).toBeTruthy();
});

it('deletes only the selected rows that the filter shows and names them', async () => {
  await navigate('/workflows');
  const workflows = ['Orders', 'Backup'].map((name) => ({ id: name, name, nodes: [], active: false }));
  const removed: string[] = [];
  vi.stubGlobal('fetch', async (url: string, init?: RequestInit) => {
    if (init?.method === 'DELETE') removed.push(url);
    return Response.json(url === '/api/workflows' ? workflows : url === '/api/workflow-executions/latest' ? [] : null);
  });
  render(Workflows);

  await fireEvent.click(await screen.findByRole('checkbox', { name: 'Select Orders' }));
  await fireEvent.click(screen.getByRole('checkbox', { name: 'Select Backup' }));
  await fireEvent.input(screen.getByRole('searchbox', { name: 'Search workflows' }), { target: { value: 'orders' } });
  await fireEvent.click(screen.getByRole('button', { name: 'Delete' }));
  expect(pending.request?.message).toContain('Orders');
  expect(pending.request?.message).not.toContain('Backup');
  settle(true);
  await vi.waitFor(() => expect(removed).toEqual(['/api/workflows/Orders']));
});
