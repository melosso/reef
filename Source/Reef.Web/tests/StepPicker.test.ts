import { fireEvent, render, screen } from '@testing-library/svelte';
import { beforeAll, expect, it, vi } from 'vitest';
import type { WorkflowNodeDefinition } from '../src/models/WorkflowNodeDefinition';
import StepPicker from '../src/workflow/StepPicker.svelte';

const step = (type: string, label: string, group: string, tooltip: string) =>
  ({ type, label, group, tooltip, icon: '', inputs: ['main'], outputs: ['main'], fields: [] }) as unknown as WorkflowNodeDefinition;
const catalog = [
  step('webhook', 'Webhook', 'Triggers', 'Starts the workflow when a request arrives'),
  step('fetch', 'Fetch', 'Sources', 'Downloads files'),
  step('if', 'If', 'Flow', 'Sends each row to true or false'),
];

beforeAll(() => {
  HTMLElement.prototype.hidePopover = vi.fn();
  HTMLElement.prototype.scrollIntoView = vi.fn();
});

const open = () => {
  const actions = { onadd: vi.fn(), onlink: vi.fn(), onclose: vi.fn() };
  render(StepPicker, { props: { catalog, links: [], ...actions } });
  return { ...actions, search: screen.getByLabelText('Find a step') };
};
const steps = () => catalog.filter((d) => screen.queryByText(d.tooltip)).map((d) => d.type);

it('shows the steps of the chosen category', async () => {
  open();
  expect(steps()).toEqual(['webhook', 'fetch', 'if']);
  await fireEvent.click(screen.getByRole('button', { name: 'Flow', hidden: true }));
  expect(steps()).toEqual(['if']);
  expect(screen.queryByRole('button', { name: 'Deliver', hidden: true })).toBeNull();
});

it('searches every category and adds the step chosen by keyboard', async () => {
  const { search, onadd } = open();
  await fireEvent.click(screen.getByRole('button', { name: 'Flow', hidden: true }));
  await fireEvent.input(search, { target: { value: 's' } });
  expect(steps()).toEqual(['webhook', 'fetch', 'if']);
  await fireEvent.input(search, { target: { value: 'download' } });
  expect(steps()).toEqual(['fetch']);
  await fireEvent.input(search, { target: { value: '' } });
  await fireEvent.keyDown(search, { key: 'ArrowDown' });
  await fireEvent.keyDown(search, { key: 'Enter' });
  expect(onadd).toHaveBeenCalledExactlyOnceWith('fetch');
});
