import { cleanup, fireEvent, render, screen, within } from '@testing-library/svelte';
import { expect, it, vi } from 'vitest';
import type { CatalogField, Config } from '../src/editor/types';
import type { FieldError } from '../src/lib/api';
import type { Workflow } from '../src/models/Workflow';
import type { WorkflowExecution } from '../src/models/WorkflowExecution';
import NodeInspector from '../src/workflow/NodeInspector.svelte';

const fields: CatalogField[] = [
  {
    key: 'RecipientsFrom',
    label: 'Recipients from',
    kind: 'select',
    default: 'Column',
    options: [
      { value: 'Column', label: 'A column' },
      { value: 'Fixed', label: 'A fixed address' },
    ],
  },
  {
    key: 'RecipientsColumn',
    label: 'Recipient column',
    kind: 'text',
    format: 'column',
    showWhen: { key: 'RecipientsFrom', values: ['Column'] },
  },
  {
    key: 'Recipients',
    label: 'Recipient',
    kind: 'text',
    showWhen: { key: 'RecipientsFrom', values: ['Fixed'] },
    pair: { columnKey: 'RecipientsColumn', modeKey: 'RecipientsFrom' },
  },
  { key: 'CcColumn', label: 'CC column', kind: 'text', format: 'column', advanced: true },
  { key: 'Cc', label: 'CC', kind: 'text', advanced: true, pair: { columnKey: 'CcColumn' } },
  { key: 'SubjectColumn', label: 'Subject column', kind: 'text', format: 'column', advanced: true },
  { key: 'Subject', label: 'Subject', kind: 'text', pair: { columnKey: 'SubjectColumn' } },
];

function open(config: Config, errors: FieldError[] = [], run: WorkflowExecution | null = null) {
  const live = $state({ id: 'mail', type: 'email', x: 0, y: 0, config });
  const workflow = { id: 'w1', name: 'Orders', version: 1, active: true, maxPasses: 1000, nodes: [live], edges: [] } as Workflow;
  render(NodeInspector, {
    props: {
      workflow,
      node: live,
      def: { type: 'email', label: 'Send email', icon: 'mail', tooltip: '', group: 'Deliver', inputs: ['main'], outputs: ['main'], fields },
      options: {},
      errors,
      run,
      dirty: false,
      testRequest: null,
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
  return live;
}

const mode = (group: string, name: string) =>
  within(screen.getByRole('radiogroup', { name: `${group} source` })).getByRole<HTMLInputElement>('radio', { name });

const text = (name: string | RegExp) => screen.getByLabelText<HTMLInputElement>(name, { selector: 'input' });

it('opens saved workflows in the mode they were saved in', () => {
  open({ RecipientsFrom: 'Fixed', Recipients: 'a@example.com', SubjectColumn: 'title' });
  expect(mode('Recipient', 'Fixed').checked).toBe(true);
  expect(text(/^Recipient\b/).value).toBe('a@example.com');
  expect(mode('Subject', 'Column').checked).toBe(true);
  expect(text('Subject').value).toBe('title');
  expect(screen.queryByText('Recipients from')).toBeNull();
  expect(screen.queryByText('Subject column')).toBeNull();
});

it('drops the column when switching to fixed and restores it when switching back', async () => {
  const node = open({ Subject: 'Hi', SubjectColumn: 'title' });
  await fireEvent.click(mode('Subject', 'Fixed'));
  expect(node.config).toEqual({ Subject: 'Hi' });
  expect(text('Subject').value).toBe('Hi');
  await fireEvent.click(mode('Subject', 'Column'));
  expect(node.config.SubjectColumn).toBe('title');
});

it('writes the mode key when the field has one', async () => {
  const node = open({ RecipientsColumn: 'email' });
  expect(mode('Recipient', 'Column').checked).toBe(true);
  await fireEvent.click(mode('Recipient', 'Fixed'));
  expect(node.config).toEqual({ RecipientsFrom: 'Fixed', RecipientsColumn: 'email' });
});

it('shows a backend error of the column on the field', () => {
  open({}, [{ nodeId: 'mail', field: 'RecipientsColumn', message: 'Recipient column is required' }]);
  expect(text(/^Recipient\b/).getAttribute('aria-invalid')).toBe('true');
});

it('keeps an advanced field under Add option until its column is set', () => {
  open({});
  expect(screen.queryByRole('radiogroup', { name: 'CC source' })).toBeNull();
  expect(screen.getByRole('option', { name: 'CC' })).toBeTruthy();
  expect(screen.queryByRole('option', { name: 'CC column' })).toBeNull();
  cleanup();
  open({ CcColumn: 'cc' });
  expect(mode('CC', 'Column').checked).toBe(true);
});

it('suggests the columns of the last input', () => {
  const sample = { columns: [{ name: 'email', type: 'string' }], items: [], files: [], total: 0 };
  open({}, [], {
    nodes: [{ nodeId: 'mail', status: 'Success', startedAt: '2026-01-01T00:00:00Z', inputSampleJson: JSON.stringify({ main: sample }) }],
  } as unknown as WorkflowExecution);
  const input = text(/^Recipient\b/);
  expect([...input.list!.options].map((o) => o.value)).toEqual(['email']);
});
