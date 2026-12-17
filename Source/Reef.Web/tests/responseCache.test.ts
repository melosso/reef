import { afterEach, describe, expect, it, vi } from 'vitest';
import { api } from '../src/lib/api';
import { peek } from '../src/lib/responseCache';
import { clearSession } from '../src/lib/session.svelte';

describe('response cache', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('keeps the last list for the next visit and drops it on sign out', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => new Response('[{"id":"a"}]', { headers: { 'content-type': 'application/json' } })),
    );
    await api.get('/api/connections');
    expect(peek('/api/connections')).toEqual([{ id: 'a' }]);

    clearSession();
    expect(peek('/api/connections')).toBeUndefined();
  });
});
