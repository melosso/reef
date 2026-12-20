import { fireEvent, render, screen } from '@testing-library/svelte';
import { afterEach, expect, it, vi } from 'vitest';
import Account from '../src/pages/Account.svelte';

afterEach(() => vi.unstubAllGlobals());

function serve(profile: object) {
  vi.stubGlobal(
    'fetch',
    vi.fn(async (url: string) => {
      const body = url.endsWith('/totp/setup') ? { secretBase32: 'ABCDEFGH', qrCodePng: '' } : profile;
      return new Response(JSON.stringify(body), { headers: { 'content-type': 'application/json' } });
    }),
  );
}

it('offers two-factor setup next to the profile fields', async () => {
  serve({ username: 'admin', displayName: 'Ada', email: 'ada@reef.local', role: 'Admin', mfaEnabled: false, emailMfaAvailable: true });
  render(Account);
  expect(((await screen.findByLabelText('Display name')) as HTMLInputElement).value).toBe('Ada');
  expect((screen.getByRole('button', { name: 'Save' }) as HTMLButtonElement).disabled).toBe(true);
  expect((screen.getByRole('button', { name: 'Enable' }) as HTMLButtonElement).disabled).toBe(false);
  await fireEvent.click(screen.getByRole('button', { name: 'Set up' }));
  expect(await screen.findByText('ABCD EFGH')).toBeTruthy();
  expect(screen.getByLabelText('Code from the app')).toBeTruthy();
});

it('asks for the password before turning off an authenticator app and blocks email codes', async () => {
  serve({ username: 'admin', email: 'ada@reef.local', role: 'Admin', mfaEnabled: true, mfaMethod: 'totp', emailMfaAvailable: true });
  render(Account);
  await fireEvent.click(await screen.findByRole('button', { name: 'Disable' }));
  expect((screen.getByRole('button', { name: 'Enable' }) as HTMLButtonElement).disabled).toBe(true);
  await fireEvent.input(screen.getByLabelText('Current password'), { target: { value: 'Secret-Pass-123' } });
  await fireEvent.click(screen.getByRole('button', { name: 'Disable' }));
  expect(await screen.findByRole('button', { name: 'Set up' })).toBeTruthy();
  const [, init] = vi.mocked(fetch).mock.calls.find(([url]) => url === '/api/account/mfa/disable')!;
  expect(JSON.parse(init!.body as string)).toEqual({ password: 'Secret-Pass-123' });
});
