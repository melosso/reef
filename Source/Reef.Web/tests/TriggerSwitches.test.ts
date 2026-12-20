import { fireEvent, render, screen } from '@testing-library/svelte';
import { expect, it, vi } from 'vitest';
import type { Workflow } from '../src/models/Workflow';
import TriggerSwitches from '../src/workflow/TriggerSwitches.svelte';

it('turns one trigger off and leaves the others on', async () => {
  const workflow = {
    id: 'w1',
    name: 'Orders',
    active: true,
    maxPasses: 1000,
    nodes: [
      { id: 'start', type: 'manual', x: 0, y: 0, config: {} },
      { id: 'tick', type: 'schedule', name: 'Every night', x: 0, y: 0, config: {} },
      { id: 'hook', type: 'webhook', x: 0, y: 0, config: {}, disabled: true },
    ],
    edges: [],
  } as Workflow;
  const onchange = vi.fn();
  render(TriggerSwitches, { props: { workflow, label: () => 'Webhook', onchange } });

  expect(screen.getAllByRole('switch')).toHaveLength(2);
  expect(screen.getByRole<HTMLInputElement>('switch', { name: 'Webhook' }).checked).toBe(false);
  await fireEvent.click(screen.getByRole('switch', { name: 'Every night' }));

  expect(onchange).toHaveBeenCalledExactlyOnceWith('tick', true);
});
