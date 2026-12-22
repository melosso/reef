import { fireEvent, render, screen } from '@testing-library/svelte';
import { expect, it, vi } from 'vitest';
import SetupPanel from '../src/workflow/SetupPanel.svelte';

const steps = [
  { id: 'q', name: 'Orders', icon: 'database', issues: [{ nodeId: 'q', field: 'ConnectionId', message: 'Orders: Connection is required' }] },
  { id: 'm', name: 'Mail', icon: 'mail', issues: [] },
];
const actions = () => ({ onopen: vi.fn(), onclose: vi.fn(), onresize: vi.fn() });

it('lists open steps first and shows completed steps on request', async () => {
  const props = { steps, general: [], checked: true, ...actions() };
  render(SetupPanel, { props });

  expect(screen.getByText('Connection is required')).toBeTruthy();
  expect(screen.queryByText('Mail')).toBeNull();
  await fireEvent.click(screen.getByRole('switch', { name: 'Show completed steps' }));
  expect(screen.getByText('Mail')).toBeTruthy();

  await fireEvent.click(screen.getByRole('button', { name: /Orders/ }));
  expect(props.onopen).toHaveBeenCalledExactlyOnceWith(steps[0]);
});

it('says complete only after a clean check', async () => {
  const view = render(SetupPanel, { props: { steps: [steps[1]], general: [], checked: false, ...actions() } });
  expect(screen.queryByText('Setup complete')).toBeNull();
  await view.rerender({ checked: true });
  expect(screen.getByText('Setup complete')).toBeTruthy();
  await view.rerender({ general: [{ message: 'Add a trigger node to start the workflow' }] });
  expect(screen.queryByText('Setup complete')).toBeNull();
});
