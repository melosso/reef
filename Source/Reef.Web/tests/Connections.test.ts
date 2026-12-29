import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/svelte';
import { afterEach, describe, expect, it, vi } from 'vitest';
import Connections from '../src/pages/Connections.svelte';
import { navigate } from '../src/lib/router.svelte';

describe('record connections', () => {
  afterEach(async () => {
    cleanup();
    await navigate('/connections');
    vi.unstubAllGlobals();
  });

  it.each([
    ['Baseport', 'API token'],
    ['TrailBase', 'Bearer token'],
  ])('tests %s using the selected table and hidden token', async (type, label) => {
    const post = vi.fn();
    vi.stubGlobal('fetch', async (url: string, init: RequestInit) => {
      if (url === '/api/dashboard/attention') return Response.json({ last24h: { runs: 0, failed: 0 } });
      if (init.method === 'POST') {
        post(url, JSON.parse(String(init.body)));
        return Response.json({ success: true, responseTimeMs: 2 });
      }
      return Response.json([]);
    });
    await navigate('/connections/new');
    render(Connections);
    const select = await screen.findByLabelText('Type');
    await fireEvent.change(select, { target: { value: type } });
    const token = screen.getByLabelText(label) as HTMLInputElement;
    expect(token.type).toBe('password');
    await fireEvent.input(screen.getByLabelText('Server URL'), { target: { value: 'https://example.test' } });
    await fireEvent.input(screen.getByLabelText('Table API name'), { target: { value: 'sales-orders' } });
    await fireEvent.input(token, { target: { value: 'sample-token' } });
    await fireEvent.click(screen.getByRole('button', { name: 'Test connection' }));
    await waitFor(() =>
      expect(post).toHaveBeenCalledWith('/api/connections/test', {
        type,
        connectionString: 'Url="https://example.test";Table="sales-orders";Token="sample-token"',
      }),
    );
    await fireEvent.change(select, { target: { value: 'Sqlite' } });
    expect((screen.getByRole('textbox', { name: /Connection string/ }) as HTMLTextAreaElement).value).toBe('');
  });
});
