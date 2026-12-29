import { fireEvent, render, screen } from '@testing-library/svelte';
import { afterEach, expect, it, vi } from 'vitest';
import { navigate } from '../src/lib/router.svelte';
import Login from '../src/pages/Login.svelte';

vi.mock('altcha', () => ({}));
afterEach(() => vi.unstubAllGlobals());

it('signs in with a backup code', async () => {
  const send = vi.fn(async (url: string, init?: RequestInit) => new Response(JSON.stringify({ url, sent: !!init }), { status: 401 }));
  vi.stubGlobal('fetch', send);
  navigate('/login?mfa=session&method=totp');
  render(Login);
  await fireEvent.click(await screen.findByRole('button', { name: 'Use a backup code' }));
  await fireEvent.input(screen.getByLabelText('Backup code'), { target: { value: 'A1B2-C3D4' } });
  expect(send.mock.calls.some(([url]) => url === '/api/auth/mfa')).toBe(false);
  await fireEvent.click(screen.getByRole('button', { name: 'Verify' }));
  const call = send.mock.calls.find(([url]) => url === '/api/auth/mfa');
  expect(JSON.parse(String(call?.[1]?.body))).toEqual({ mfaSessionId: 'session', code: 'A1B2-C3D4' });
});
