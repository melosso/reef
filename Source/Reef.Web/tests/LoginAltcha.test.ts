import { fireEvent, render, screen } from '@testing-library/svelte';
import { afterEach, expect, it, vi } from 'vitest';
import Login from '../src/pages/Login.svelte';
import { navigate } from '../src/lib/router.svelte';

vi.mock('altcha', () => ({}));
afterEach(() => vi.unstubAllGlobals());

it('solves a new challenge after a failed sign-in', async () => {
  vi.stubGlobal('fetch', async () => new Response(null, { status: 401 }));
  navigate('/login');
  const { container } = render(Login);
  const verify = vi.fn();
  Object.assign(container.querySelector('altcha-widget')!, { verify });

  await fireEvent.submit(screen.getByRole('button', { name: 'Sign in' }).closest('form')!);

  await vi.waitFor(() => expect(verify).toHaveBeenCalledOnce());
});
