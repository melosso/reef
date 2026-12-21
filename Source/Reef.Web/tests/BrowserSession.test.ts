import { afterEach, expect, it, vi } from 'vitest';
import { api } from '../src/lib/api';
import { clearSession, refresh, restoreFromCookie, session, storeSession } from '../src/lib/session.svelte';

const user = { username: 'test', role: 'User', token: 'access' };

afterEach(() => {
  clearSession();
  vi.unstubAllGlobals();
});

it('restores a session through the cookie without persisting the access token', async () => {
  const fetch = vi.fn(async () => Response.json(user));
  vi.stubGlobal('fetch', fetch);

  expect(await restoreFromCookie()).toBe(true);
  expect(fetch).toHaveBeenCalledWith('/api/auth/refresh', { method: 'POST', credentials: 'same-origin' });
  expect(session.token).toBe(user.token);
  expect(localStorage.getItem('reef_token')).toBeNull();
  expect(sessionStorage.getItem('reef_token')).toBeNull();
});

it('ignores a refresh that finishes after sign out', async () => {
  storeSession(user);
  vi.stubGlobal('fetch', async () => Response.json({ ...user, token: 'new' }));
  const pending = refresh();
  clearSession();
  await pending;
  expect(session.token).toBeNull();
});

it('drops an expired access token without revoking the browser session', async () => {
  storeSession(user);
  const fetch = vi.fn().mockResolvedValueOnce(new Response(null, { status: 401 })).mockResolvedValueOnce(Response.json(user));
  vi.stubGlobal('fetch', fetch);
  await expect(api.get('/api/workflows')).rejects.toMatchObject({ status: 401 });
  expect(session.token).toBeNull();
  expect(await restoreFromCookie()).toBe(true);
  expect(fetch.mock.calls.map(([url]) => url)).toEqual(['/api/workflows', '/api/auth/refresh']);
});
