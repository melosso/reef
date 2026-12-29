import { fireEvent, render, screen } from '@testing-library/svelte';
import { afterEach, expect, it, vi } from 'vitest';
import OidcTab from '../src/components/admin/OidcTab.svelte';
import { api } from '../src/lib/api';

afterEach(() => vi.restoreAllMocks());

it('shows no form until the saved settings are loaded', async () => {
  vi.spyOn(api, 'get').mockRejectedValueOnce(new Error('Unavailable')).mockResolvedValue({ name: 'Pocket ID', isEnabled: true });
  render(OidcTab);
  const retry = await screen.findByRole('button', { name: 'Try again' });
  expect(screen.queryByLabelText('Issuer URL')).toBeNull();
  await fireEvent.click(retry);
  expect(((await screen.findByLabelText('Provider name')) as HTMLInputElement).value).toBe('Pocket ID');
});
