import { fireEvent, render, screen } from '@testing-library/svelte';
import { expect, it, vi } from 'vitest';
import WorkflowNodeCard from '../src/workflow/WorkflowNodeCard.svelte';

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
