import { cleanup, fireEvent, render, screen } from '@testing-library/svelte';
import { afterEach, describe, expect, it, vi } from 'vitest';
import Connections from '../src/pages/Connections.svelte';
import { insertSecret } from '../src/lib/insertSecret';
import { navigate } from '../src/lib/router.svelte';

describe('secrets in connection strings', () => {
  afterEach(async () => {
    cleanup();
    await navigate('/connections');
    vi.unstubAllGlobals();
  });

  it('replaces the example password, or inserts at the cursor', () => {
    expect(insertSecret('User=a;Password=***;', '{{secret:$& Erp}}')).toBe('User=a;Password={{secret:$& Erp}};');
    expect(insertSecret('Password=;Port=1', '{{secret:Erp}}', 9)).toBe('Password={{secret:Erp}};Port=1');
  });

  it('offers connection passwords only', async () => {
    const secrets = [
      { id: '1', name: 'Erp', type: 'ConnectionPassword', host: 'db.test' },
      { id: '2', name: 'Api', type: 'Bearer', host: 'https://api.test' },
    ];
    vi.stubGlobal('fetch', async (url: string) =>
      Response.json(url === '/api/secrets' ? secrets : url === '/api/dashboard/attention' ? { last24h: { runs: 0, failed: 0 } } : []),
    );
    await navigate('/connections/new');
    render(Connections);
    const select = (await screen.findByLabelText('Insert secret')) as HTMLSelectElement;
    expect([...select.options].map((o) => o.value)).toEqual(['', 'Erp']);
    await fireEvent.click(screen.getByRole('button', { name: 'Insert example' }));
    await fireEvent.change(select, { target: { value: 'Erp' } });
    expect((screen.getByLabelText('Connection string') as HTMLTextAreaElement).value).toContain('Password={{secret:Erp}};');
  });
});
