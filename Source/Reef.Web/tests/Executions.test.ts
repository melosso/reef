import { fireEvent, render, screen } from '@testing-library/svelte';
import { afterEach, expect, it, vi } from 'vitest';
import { navigate } from '../src/lib/router.svelte';
import Executions from '../src/pages/Executions.svelte';

afterEach(() => vi.unstubAllGlobals());

it('filters by text and age, and offers a retry for an unknown run', async () => {
  const urls: string[] = [];
  vi.spyOn(console, 'error').mockImplementation(() => {});
  vi.stubGlobal('fetch', async (url: string) => {
    urls.push(url);
    if (url === '/api/workflow-executions/unknown') return Response.json(null, { status: 404 });
    if (url.startsWith('/api/workflow-executions?')) return Response.json({ data: [], totalCount: 0, totalPages: 1 });
    return Response.json(url === '/api/workflows' ? [] : null);
  });
  await navigate('/executions/unknown?hours=24');
  render(Executions);

  expect(await screen.findByRole('button', { name: 'Try again' })).toBeTruthy();
  expect(screen.queryByText('Loading run')).toBeNull();
  await fireEvent.input(screen.getByRole('searchbox', { name: 'Search runs', hidden: true }), { target: { value: 'refused' } });
  await vi.waitFor(() => expect(urls.some((url) => url.includes('search=refused') && url.includes('hours=24'))).toBe(true));
});
