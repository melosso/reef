import { afterEach, describe, expect, it, vi } from 'vitest';
import { api, ApiError } from '../src/lib/api';
import { connection } from '../src/lib/connectivity.svelte';

describe('api when the backend is offline', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('throws an unreachable error and marks the connection offline', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => Promise.reject(new TypeError('Failed to fetch'))),
    );
    await expect(api.get('/api/jobs')).rejects.toMatchObject({ status: 0 });
    await expect(api.get('/api/jobs')).rejects.toBeInstanceOf(ApiError);
    expect(connection.state).toBe('offline');
  });

  it('marks the connection restored once a request succeeds', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => new Response('[]', { headers: { 'content-type': 'application/json' } })),
    );
    await expect(api.get('/api/jobs')).resolves.toEqual([]);
    expect(connection.state).toBe('restored');
  });
});
