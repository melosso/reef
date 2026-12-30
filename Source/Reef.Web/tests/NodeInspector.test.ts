import { fireEvent, render, screen, waitFor } from '@testing-library/svelte';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { api } from '../src/lib/api';
import { pending, settle } from '../src/lib/confirm.svelte';
import type { Workflow } from '../src/models/Workflow';
import NodeInspector from '../src/workflow/NodeInspector.svelte';

beforeEach(() => {
  vi.spyOn(api, 'post').mockResolvedValue({ url: '/webhooks/workflows/abc', token: 'abc', version: 2 });
});

afterEach(() => {
  settle(false);
  vi.restoreAllMocks();
});

function open(config: Record<string, unknown>, step: { dirty?: boolean; inputs?: string[]; type?: string; group?: string } = {}) {
  const node = { id: 'hook', type: step.type ?? 'webhook', x: 0, y: 0, config };
  const workflow = { id: 'w1', name: 'Orders', version: 1, active: true, maxPasses: 1000, nodes: [node], edges: [] } as Workflow;
  const onversion = vi.fn();
  render(NodeInspector, {
    props: {
      workflow,
      node,
      def: {
        type: step.type ?? 'webhook',
        label: 'Webhook',
        icon: 'webhook',
        tooltip: '',
        group: step.group ?? 'Triggers',
        inputs: step.inputs ?? [],
        outputs: ['main'],
        fields: [],
      },
      options: {},
      errors: [],
      run: null,
      dirty: step.dirty ?? false,
      testRequest: null,
      renameRequest: null,
      onversion,
      onchange: vi.fn(),
      onrename: vi.fn(),
      onremove: vi.fn(),
      onclose: vi.fn(),
      onnote: vi.fn(),
      onresize: vi.fn(),
      labelOf: (id: string) => id,
    },
  });
  return onversion;
}

it('creates the first URL without asking', async () => {
  const onversion = open({});
  await fireEvent.click(screen.getByRole('button', { name: 'Create URL' }));
  await waitFor(() => expect(onversion).toHaveBeenCalledExactlyOnceWith(2, 'hook'));
  expect(pending.request).toBeNull();
});

it('replaces a URL only after confirmation', async () => {
  const onversion = open({ TokenHash: 'old' });
  const button = screen.getByRole('button', { name: 'Replace URL' });

  await fireEvent.click(button);
  expect(pending.request?.danger).toBe(true);
  settle(false);
  await Promise.resolve();
  expect(api.post).not.toHaveBeenCalled();

  await fireEvent.click(button);
  settle(true);
  await waitFor(() => expect(onversion).toHaveBeenCalledExactlyOnceWith(2, 'hook'));
});

it('resizes the expanded panel apart from the docked width', async () => {
  open({});
  await fireEvent.click(screen.getByRole('button', { name: 'Show input, settings and output side by side' }));
  const grip = screen.getByRole('button', { name: 'Resize panel' });
  const panel = grip.parentElement!;
  vi.spyOn(panel, 'offsetWidth', 'get').mockReturnValue(1180);

  await fireEvent.keyDown(grip, { key: 'ArrowLeft' });
  expect(panel.style.getPropertyValue('--wide')).toBe('1204px');
  expect(localStorage.getItem('reef.inspectorWideWidth')).toBe('1204');
  expect(localStorage.getItem('reef.inspectorWidth')).toBeNull();

  await fireEvent.dblClick(grip);
  expect(panel.style.getPropertyValue('--wide')).toBe('');
  expect(localStorage.getItem('reef.inspectorWideWidth')).toBeNull();
});

it('tests unsaved settings', async () => {
  vi.mocked(api.post).mockResolvedValue({ outputs: {}, warning: null });
  open({ Query: 'SELECT 2' }, { dirty: true, inputs: ['main'] });
  await fireEvent.click(screen.getByRole('tab', { name: 'Output' }));
  await fireEvent.click(screen.getByRole('button', { name: 'Test step' }));
  expect(api.post).toHaveBeenCalledWith('/api/workflows/w1/nodes/hook/test-draft', {
    workflow: expect.objectContaining({ nodes: [expect.objectContaining({ id: 'hook', config: { Query: 'SELECT 2' } })] }),
    rows: [],
    results: {},
    changed: [],
  });
});

it('uses the test result of the step before it as input', async () => {
  vi.mocked(api.post).mockResolvedValue({ outputs: {}, warning: null });
  const sample = (id: number) => ({ columns: [], items: [{ id }], files: [], total: 1 });
  const before = { id: 'api', type: 'fetch', x: 0, y: 0, config: {} };
  const node = { id: 'split', type: 'splitout', x: 0, y: 0, config: {} };
  const old = (nodeId: string) => ({
    nodeId,
    status: 'Success',
    inputSampleJson: JSON.stringify({ main: sample(1) }),
    outputSampleJson: JSON.stringify({ main: sample(1) }),
  });
  render(NodeInspector, {
    props: {
      workflow: {
        name: '',
        active: false,
        maxPasses: 1,
        nodes: [before, node],
        edges: [{ from: 'api', fromPort: 'main', to: 'split', toPort: 'main' }],
      },
      node,
      def: {
        type: 'splitout',
        label: 'Split out',
        icon: '',
        tooltip: '',
        group: 'Transform',
        inputs: ['main'],
        outputs: ['main'],
        fields: [],
      },
      options: {},
      errors: [],
      run: { nodes: [old('api'), old('split')] } as never,
      tests: { api: { outputs: { main: sample(2) }, print: '', order: 1 } },
      dirty: true,
      testRequest: { id: 'split', n: 1 },
      renameRequest: null,
      onversion: vi.fn(),
      onchange: vi.fn(),
      onrename: vi.fn(),
      onremove: vi.fn(),
      onclose: vi.fn(),
      onnote: vi.fn(),
      onresize: vi.fn(),
      labelOf: (id: string) => id,
    },
  });
  await waitFor(() =>
    expect(api.post).toHaveBeenCalledWith('/api/workflows/nodes/split/test-draft', expect.objectContaining({ rows: [{ id: 2 }] })),
  );
});

it('tests a command only after confirmation', async () => {
  vi.mocked(api.post).mockResolvedValue({ outputs: {}, warning: null });
  open({ Command: 'DELETE FROM Items' }, { dirty: true, inputs: ['main'], type: 'command', group: 'Hooks' });
  await fireEvent.click(screen.getByRole('tab', { name: 'Output' }));
  const button = screen.getByRole('button', { name: 'Test step' });

  await fireEvent.click(button);
  settle(false);
  await Promise.resolve();
  expect(api.post).not.toHaveBeenCalled();

  await fireEvent.click(button);
  settle(true);
  await waitFor(() => expect(api.post).toHaveBeenCalledOnce());
});
