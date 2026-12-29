import { afterEach, describe, expect, it, vi } from 'vitest';
import { api } from '../src/lib/api';
import { pending, settle } from '../src/lib/confirm.svelte';
import { notify } from '../src/lib/notify';
import { runWorkflow } from '../src/lib/workflows';
import type { Workflow } from '../src/models/Workflow';

const workflow = (config: Record<string, unknown> | null): Workflow => ({
  id: '01ARZ3NDEKTSV4RRFFQ69G5FAV',
  name: 'Invoices',
  active: false,
  maxPasses: 1000,
  nodes: [{ id: 'start', type: 'manual', x: 0, y: 0, config: {} }, ...(config ? [{ id: 'mail', type: 'email', x: 0, y: 0, config }] : [])],
  edges: [],
});

describe('runWorkflow', () => {
  afterEach(() => {
    settle(false);
    vi.restoreAllMocks();
  });

  it('starts the requested trigger without changing the default run URL', async () => {
    const post = vi.spyOn(api, 'post').mockResolvedValue({ status: 'Success' });
    const doc = workflow(null);
    await runWorkflow(doc, 'tick & run');
    await runWorkflow(doc);
    expect(post).toHaveBeenNthCalledWith(1, `/api/workflows/${doc.id}/run?trigger=tick%20%26%20run`);
    expect(post).toHaveBeenNthCalledWith(2, `/api/workflows/${doc.id}/run`);
  });

  it('repeats a run with its own request', async () => {
    const post = vi.spyOn(api, 'post').mockResolvedValue({ status: 'Success' });
    await runWorkflow(workflow(null), undefined, 'run1');
    expect(post).toHaveBeenCalledExactlyOnceWith('/api/workflow-executions/run1/retry');
  });

  it('sends no request for an email run the user declines', async () => {
    const post = vi.spyOn(api, 'post').mockResolvedValue({ status: 'Success' });
    const run = runWorkflow(workflow({}));
    await vi.waitFor(() => expect(pending.request).not.toBeNull());
    settle(false);

    expect(await run).toBeNull();
    expect(post).not.toHaveBeenCalled();
  });

  it('runs an email workflow after confirmation', async () => {
    const post = vi.spyOn(api, 'post').mockResolvedValue({ status: 'Success' });
    const run = runWorkflow(workflow({}));
    await vi.waitFor(() => expect(pending.request).not.toBeNull());
    settle(true);

    expect(await run).toEqual({ status: 'Success' });
    expect(post).toHaveBeenCalledOnce();
  });

  it('runs without asking when emails wait for approval or there is no email step', async () => {
    const post = vi.spyOn(api, 'post').mockResolvedValue({ status: 'Success' });

    await runWorkflow(workflow({ RequireApproval: true }));
    await runWorkflow(workflow(null));

    expect(pending.request).toBeNull();
    expect(post).toHaveBeenCalledTimes(2);
  });

  it.each([
    ['Success', '2026-01-01T10:00:00Z', 'Invoices completed in 0ms'],
    ['Success', '2026-01-01T10:00:01.210Z', 'Invoices completed in 1.21s'],
    ['Waiting', null, 'Invoices waits for a decision in the Inbox'],
  ])('says the run is queued, then how it ended: %s %s', async (status, completedAt, message) => {
    vi.spyOn(api, 'post').mockResolvedValue({ status, startedAt: '2026-01-01T10:00:00Z', completedAt });
    const info = vi.spyOn(notify, 'info');
    const success = vi.spyOn(notify, 'success');

    const run = runWorkflow(workflow(null));
    expect(info).toHaveBeenLastCalledWith('Invoices queued', expect.anything());
    expect(success).not.toHaveBeenCalled();
    await run;

    expect((status === 'Waiting' ? info : success).mock.lastCall?.[0]).toBe(message);
  });

  it('warns when the run went on past a failed step', async () => {
    vi.spyOn(api, 'post').mockResolvedValue({ status: 'Success', errorMessage: 'Save: 1 rows were not written' });
    const warning = vi.spyOn(notify, 'warning');
    await runWorkflow(workflow(null));
    expect(warning).toHaveBeenLastCalledWith(
      'Invoices finished with a warning',
      expect.objectContaining({ description: 'Save: 1 rows were not written' }),
    );
  });
});
