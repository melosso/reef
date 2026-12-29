import { fireEvent, render, screen, within } from '@testing-library/svelte';
import { afterEach, describe, expect, it, vi } from 'vitest';
import SystemTab from '../src/components/admin/SystemTab.svelte';
import LogsTab from '../src/components/admin/LogsTab.svelte';
import AuditTab from '../src/components/admin/AuditTab.svelte';
import { navigate } from '../src/lib/router.svelte';

const entry = {
  line: 42,
  timestamp: '2026-12-19 10:34:59',
  severity: 'Error',
  level: 'ERR',
  message: '[Orders] Import failed',
  details: 'Timeout exception\n   at Import.Execute()',
};

describe('admin monitoring', () => {
  afterEach(() => vi.unstubAllGlobals());

  it('shows full severity and seconds, expands and copies the entire event', async () => {
    const writeText = vi.fn();
    vi.stubGlobal('navigator', { clipboard: { writeText } });
    vi.stubGlobal('fetch', async () =>
      Response.json({
        data: [entry],
        counts: { Error: 1 },
        totalCount: 1,
        totalPages: 1,
        fileName: 'reef-20261219.log',
      }),
    );
    render(LogsTab);
    const table = within(screen.getByRole('table'));
    expect(await table.findByText('Error')).toBeTruthy();
    expect(table.getByText(entry.timestamp)).toBeTruthy();
    await fireEvent.click(table.getByText(entry.message));
    expect(table.getByText(/Timeout exception/).closest('details')?.open).toBe(true);
    await fireEvent.click(table.getByRole('button', { name: 'Copy log entry' }));
    expect(writeText).toHaveBeenCalledWith(`${entry.timestamp} [ERR] ${entry.message}\n${entry.details}`);
  });

  it('shows entries from a server without file or line metadata', async () => {
    vi.stubGlobal('fetch', async () =>
      Response.json({
        data: [
          { level: 'INF', message: 'Started' },
          { level: 'WRN', message: 'Slow query' },
        ],
        totalCount: 2,
        totalPages: 1,
      }),
    );
    render(LogsTab);
    const table = within(screen.getByRole('table'));
    expect(await table.findByText('Information')).toBeTruthy();
    expect(table.getByText('Warning')).toBeTruthy();
    expect(table.queryByText('No application log file found')).toBeNull();
  });

  it('filters the whole log by severity and search, resetting pagination', async () => {
    await navigate('/admin/logs?page=2');
    const fetch = vi.fn(async (url: string) => {
      const match = url.includes('level=Error') && url.includes('search=timeout');
      return Response.json({ data: match ? [entry] : [], counts: { Error: 8 }, totalCount: 8, totalPages: 2, fileName: 'reef.log' });
    });
    vi.stubGlobal('fetch', fetch);
    render(LogsTab);
    await fireEvent.click(await screen.findByRole('button', { name: 'Error 8' }));
    await fireEvent.input(screen.getByRole('searchbox'), { target: { value: 'timeout' } });
    expect(await screen.findByText(entry.message)).toBeTruthy();
    expect(fetch.mock.calls.at(-1)?.[0]).toBe('/api/admin/logs?page=1&pageSize=100&level=Error&search=timeout');
    await fireEvent.click(screen.getByRole('checkbox', { name: 'And above' }));
    expect(fetch.mock.calls.at(-1)?.[0]).toBe('/api/admin/logs?page=1&pageSize=100&minimumLevel=Error&search=timeout');
  });

  it('links events across rolling files to the filtered run', async () => {
    const id = '01JKJVC00JMZFBK6S7VAD0FB58';
    await navigate(`/admin/logs?execution=${id}`);
    const fetch = vi.fn(async (url: string) => {
      const data = ['first.log', 'second.log'].map((fileName) => ({ ...entry, fileName, executionId: id }));
      return Response.json({ data, counts: { Error: 2 }, totalCount: 2, totalPages: 1, url });
    });
    vi.stubGlobal('fetch', fetch);
    render(LogsTab);
    const links = await screen.findAllByRole('link', { name: 'View run' });
    expect(links).toHaveLength(2);
    expect(links[0].getAttribute('href')).toBe(`/executions/${id}`);
    expect(fetch.mock.calls[0][0]).toContain(`hours=0&execution=${id}`);
    await fireEvent.click(screen.getByRole('button', { name: 'Clear run filter' }));
    expect(fetch.mock.calls.at(-1)?.[0]).not.toContain('execution=');
    await navigate('/admin/logs');
  });

  it('distinguishes a failed request from an empty file and recovers on refresh', async () => {
    vi.stubGlobal(
      'fetch',
      vi
        .fn()
        .mockResolvedValueOnce(new Response(null, { status: 500 }))
        .mockResolvedValueOnce(Response.json({ fileName: null, counts: {}, data: [], totalCount: 0, totalPages: 0 })),
    );
    render(LogsTab);
    expect(await screen.findByText('Logs unavailable')).toBeTruthy();
    await fireEvent.click(screen.getByRole('button', { name: 'Refresh' }));
    expect(await screen.findByText('No application log file found')).toBeTruthy();
    expect(screen.queryByText('Refresh failed')).toBeNull();
  });

  it('links to failed runs and flags a database at its configured alert threshold', async () => {
    vi.stubGlobal('fetch', async (url: string) => {
      if (url !== '/api/admin/metrics') return Response.json({});
      return Response.json({
        workflows: { active: 2, total: 4 },
        executions: { running: 1, failedLast24h: 3 },
        system: { databaseSizeMb: 512, databaseSizeThresholdMb: 512 },
        recentStats: { last7Days: { total: 15, success: 12, failed: 3, avgDurationMs: 1200 } },
      });
    });
    render(SystemTab);
    expect(await screen.findByText('Threshold reached')).toBeTruthy();
    expect(screen.getByRole('link', { name: '3' }).getAttribute('href')).toBe('/executions?status=Failed&hours=24');
    expect(screen.getByText('12 succeeded')).toBeTruthy();
  });

  it('offers recorded audit actions and shows the actor, address and changes', async () => {
    await navigate('/admin/audit');
    const fetch = vi.fn(async (url: string) =>
      Response.json({
        entityTypes: ['Workflow'],
        actions: ['DeleteRun'],
        totalPages: 1,
        totalCount: 1,
        data: url.includes('action=DeleteRun')
          ? [
              {
                id: 'a',
                entityType: 'Workflow',
                action: 'DeleteRun',
                performedBy: 'Sam',
                ipAddress: '192.0.2.1',
                changes: '{"run":"failed"}',
              },
            ]
          : [],
      }),
    );
    vi.stubGlobal('fetch', fetch);
    render(AuditTab);
    await screen.findByRole('option', { name: 'Delete run' });
    await fireEvent.change(screen.getByLabelText('Action'), { target: { value: 'DeleteRun' } });
    expect(await screen.findByText('Sam')).toBeTruthy();
    expect(screen.getByText('192.0.2.1')).toBeTruthy();
    await fireEvent.click(screen.getByRole('button', { name: 'Show changes' }));
    expect(screen.getByText(/"run": "failed"/)).toBeTruthy();
  });
});
