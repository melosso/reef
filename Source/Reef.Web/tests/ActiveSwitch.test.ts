import { fireEvent, render, screen } from '@testing-library/svelte';
import { afterEach, expect, it, vi } from 'vitest';
import ActiveSwitch from '../src/workflow/ActiveSwitch.svelte';
import { triggerHint } from '../src/lib/workflows';
import type { Workflow } from '../src/models/Workflow';

const node = (type: string, disabled = false) => ({ id: type, type, x: 0, y: 0, config: {}, disabled });
const workflow = (over: Partial<Workflow> = {}): Workflow => ({
  id: 'w1',
  version: 3,
  name: 'Orders',
  active: false,
  maxPasses: 1000,
  nodes: [node('schedule')],
  edges: [],
  ...over,
});

afterEach(() => vi.unstubAllGlobals());

it('sends the active state and reports the committed revision', async () => {
  const fetch = vi.fn(async () => Response.json({ version: 4 }));
  vi.stubGlobal('fetch', fetch);
  const onchange = vi.fn();
  const onsaved = vi.fn();
  render(ActiveSwitch, { workflow: workflow(), onchange, onsaved });

  await fireEvent.click(screen.getByRole('switch', { name: 'Active' }));

  await vi.waitFor(() => expect(onsaved).toHaveBeenCalledWith(true, 4));
  const [url, init] = fetch.mock.calls[0] as unknown as [string, RequestInit];
  expect([url, init.method, init.body]).toEqual(['/api/workflows/w1/active', 'PUT', '{"active":true,"version":3}']);
  expect(onchange.mock.calls).toEqual([[true]]);
});

it('goes back when saving fails and waits for the first save of a new workflow', async () => {
  const fetch = vi.fn(async () => Response.json({ message: 'Workflow changed' }, { status: 409 }));
  vi.stubGlobal('fetch', fetch);
  const onchange = vi.fn();
  const onsaved = vi.fn();
  const first = render(ActiveSwitch, { workflow: workflow(), onchange, onsaved });
  await fireEvent.click(screen.getByRole('switch', { name: 'Active' }));
  await vi.waitFor(() => expect(onchange.mock.calls).toEqual([[true], [false]]));
  expect(onsaved).not.toHaveBeenCalled();
  first.unmount();

  fetch.mockClear();
  render(ActiveSwitch, { workflow: workflow({ id: null }), onchange, onsaved });
  await fireEvent.click(screen.getByRole('switch', { name: 'Active' }));
  expect(onchange).toHaveBeenLastCalledWith(true);
  expect(fetch).not.toHaveBeenCalled();
});

it('explains what the switch does for the triggers in use', () => {
  expect(triggerHint(workflow({ active: true }))).toBe('Runs on its schedule. Disable to stop it.');
  expect(triggerHint(workflow({ nodes: [node('schedule'), node('webhook')] }))).toBe(
    'Schedule and webhook are stopped. You can still run it by hand.',
  );
  expect(triggerHint(workflow({ nodes: [node('manual'), node('schedule', true)] }))).toBe(
    'Add a schedule, webhook or queue trigger first. This changes nothing yet.',
  );
});
