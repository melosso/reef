import { fireEvent, render, screen } from '@testing-library/svelte';
import { expect, it, vi } from 'vitest';
import WorkflowNodeCard from '../src/workflow/WorkflowNodeCard.svelte';

vi.mock('@xyflow/svelte', async (original) => ({ ...(await original<object>()), Handle: () => {} }));

it.each([false, true])('lets users toggle a trigger on the canvas when disabled is %s', async (disabled) => {
  const toggle = vi.fn();
  const start = vi.fn();
  const data = { name: 'Every night', icon: 'clock', inputs: [], outputs: [], trigger: true, disabled, toggle, start };
  render(WorkflowNodeCard, {
    props: {
      id: 'tick',
      type: 'step',
      data,
      selected: true,
      selectable: true,
      draggable: true,
      dragging: false,
      deletable: false,
      zIndex: 0,
      isConnectable: true,
      positionAbsoluteX: 0,
      positionAbsoluteY: 0,
    },
  });

  const run = screen.queryByRole('button', { name: 'Run workflow' });
  if (disabled) expect(run).toBeNull();
  else {
    await fireEvent.click(run!);
    expect(start).toHaveBeenCalledOnce();
  }
  expect(!!screen.queryByText('Off')).toBe(disabled);
  await fireEvent.click(screen.getByRole('button', { name: disabled ? 'Enable' : 'Disable' }));
  expect(toggle).toHaveBeenCalledOnce();
});

it('connects used and open outputs from the canvas and shows the note', async () => {
  const append = vi.fn();
  const data = {
    name: 'Amount',
    icon: 'split',
    inputs: ['main'],
    outputs: ['auto', 'fallback'],
    open: ['fallback'],
    note: 'Ask finance',
    append,
  };
  render(WorkflowNodeCard, {
    props: {
      id: 'amount',
      type: 'step',
      data,
      selected: false,
      selectable: true,
      draggable: true,
      dragging: false,
      deletable: false,
      zIndex: 0,
      isConnectable: true,
      positionAbsoluteX: 0,
      positionAbsoluteY: 0,
    },
  });

  await fireEvent.click(screen.getByRole('button', { name: 'Add or connect a step after auto' }));
  await fireEvent.click(screen.getByRole('button', { name: 'Add or connect a step after fallback' }));

  expect(append.mock.calls).toEqual([['auto'], ['fallback']]);
  expect(screen.getByText('Ask finance')).toBeTruthy();
});
