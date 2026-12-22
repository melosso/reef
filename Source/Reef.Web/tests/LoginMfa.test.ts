import { render, screen } from '@testing-library/svelte';
import { afterEach, expect, it, vi } from 'vitest';
import Login from '../src/pages/Login.svelte';
import { navigate } from '../src/lib/router.svelte';

vi.mock('altcha', () => ({}));
afterEach(() => vi.unstubAllGlobals());

it('asks for the code after single sign-on', async () => {
  vi.stubGlobal('fetch', async () => new Response(null, { status: 401 }));
  navigate('/login?mfa=session&method=email');
  render(Login);
  expect(await screen.findByText('Enter the 6-digit code sent to your email address.')).toBeTruthy();
});
