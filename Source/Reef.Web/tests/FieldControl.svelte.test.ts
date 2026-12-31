import { fireEvent, render, screen } from '@testing-library/svelte';
import { expect, it, vi } from 'vitest';
import FieldControl from '../src/editor/FieldControl.svelte';
import type { CatalogField, Config } from '../src/editor/types';

function open(field: CatalogField, saved: Config, columns: string[] = []) {
  const config = $state(saved);
  render(FieldControl, { props: { field, config, options: {}, columns, onchange: vi.fn() } });
  return config;
}

const roles: CatalogField = {
  key: 'ApproverRoles',
  label: 'Approver roles',
  kind: 'json',
  options: [
    { value: 'Admin', label: 'Admin' },
    { value: 'User', label: 'User' },
  ],
};

it('edits approver roles as checkboxes and keeps unknown saved roles visible', async () => {
  const config = open(roles, { ApproverRoles: '["Auditor"]' });
  expect(screen.getByLabelText<HTMLInputElement>('Auditor').checked).toBe(true);
  await fireEvent.click(screen.getByLabelText('Admin'));
  expect(config.ApproverRoles).toEqual(['Auditor', 'Admin']);
  await fireEvent.click(screen.getByLabelText('Auditor'));
  await fireEvent.click(screen.getByLabelText('Admin'));
  expect(config).toEqual({});
});

it('saves a custom endpoint as a secret and its path as a step setting', async () => {
  const field: CatalogField = { key: 'SecretId', label: 'Secret', kind: 'select', required: true, optionsSource: 'model-secrets' };
  const sent: unknown[] = [];
  vi.stubGlobal('fetch', async (url: string, init?: RequestInit) => {
    if (init?.method === 'POST') sent.push(JSON.parse(String(init.body)));
    return new Response(init?.method === 'POST' ? '{"id":"s1"}' : '[]', { headers: { 'Content-Type': 'application/json' } });
  });
  const config = open(field, {});
  await fireEvent.change(screen.getByLabelText('Provider'), { target: { value: 'Custom endpoint' } });
  await fireEvent.input(await screen.findByLabelText('Address'), { target: { value: 'https://llm.example.com/team/v1/' } });
  await fireEvent.click(screen.getByRole('button', { name: 'Save key' }));
  await vi.waitFor(() => expect(config).toEqual({ SecretId: 's1', Path: '/team/v1' }));
  expect(sent).toEqual([{ name: 'Custom endpoint', type: 'Bearer', value: 'none', host: 'https://llm.example.com' }]);
  vi.unstubAllGlobals();
});

it('lists the models of the selected secret and keeps a saved model that is not in the list', async () => {
  const model: CatalogField = { key: 'Model', label: 'Model', kind: 'text', optionsSource: 'models' };
  vi.stubGlobal('fetch', async () => new Response('["small","large"]', { headers: { 'Content-Type': 'application/json' } }));
  const config = open(model, { SecretId: 'a', Model: 'retired' });
  const select = await screen.findByRole<HTMLSelectElement>('combobox', { name: 'Model' });
  await vi.waitFor(() =>
    expect(select.isConnected && [...(select.options ?? [])].map((o) => o.value)).toEqual(['', 'retired', 'small', 'large']),
  );
  await fireEvent.change(select, { target: { value: 'large' } });
  expect(config.Model).toBe('large');
  vi.unstubAllGlobals();
});

it('suggests the next column after a comma', () => {
  open({ key: 'KeyColumns', label: 'Key columns', kind: 'text', format: 'columns' }, { KeyColumns: 'order_id, ' }, ['order_id', 'line_no']);
  const input = screen.getByLabelText<HTMLInputElement>('Key columns');
  expect([...input.list!.options].map((o) => o.value)).toEqual(['order_id, line_no']);
});

it('adds the input columns that have no mapping yet', async () => {
  const columns: CatalogField[] = [
    { key: 'sourceColumn', label: 'Source', kind: 'text', required: true, format: 'column' },
    { key: 'targetColumn', label: 'Target', kind: 'text', required: true },
  ];
  const config = open(
    { key: 'Columns', label: 'Columns', kind: 'table', columns },
    { Columns: [{ sourceColumn: 'id', targetColumn: 'order_id' }] },
    ['id', 'total'],
  );
  await fireEvent.click(screen.getByRole('button', { name: 'Add input columns' }));
  expect(config.Columns).toEqual([
    { sourceColumn: 'id', targetColumn: 'order_id' },
    { sourceColumn: 'total', targetColumn: 'total' },
  ]);
  expect(screen.queryByRole('button', { name: 'Add input columns' })).toBeNull();
});

it('keeps unavailable formats visible and lets users replace a saved selection', async () => {
  const config = open(
    {
      key: 'Format',
      label: 'Format',
      kind: 'select',
      options: [
        { value: 'CSV', label: 'CSV' },
        { value: 'MARKITDOWN', label: 'MarkItDown', disabledReason: 'MarkItDown unavailable on this host.' },
      ],
    },
    { Format: 'MARKITDOWN' },
  );
  const format = screen.getByRole<HTMLSelectElement>('combobox');
  expect(format.value).toBe('MARKITDOWN');
  expect(screen.getByRole<HTMLOptionElement>('option', { name: 'MarkItDown' }).disabled).toBe(true);
  await fireEvent.change(format, { target: { value: 'CSV' } });
  expect(config.Format).toBe('CSV');
});

it('adds a dropped key to a column field as a dot path', async () => {
  const config = open({ key: 'KeyColumns', label: 'Key columns', kind: 'text', format: 'columns' }, { KeyColumns: 'id' });
  await fireEvent.drop(screen.getByLabelText('Key columns'), { dataTransfer: { getData: () => '["monitors",0,"name"]' } });
  expect(config.KeyColumns).toBe('id, monitors.0.name');
});

it('names a new column after the dropped key', async () => {
  const columns: CatalogField[] = [{ key: 'name', label: 'Column', kind: 'text', format: 'newColumn' }];
  const config = open({ key: 'Fields', label: 'Fields', kind: 'table', columns }, { Fields: [{ name: '' }] });
  await fireEvent.drop(screen.getByRole('textbox', { name: 'Column' }), { dataTransfer: { getData: () => '["monitors",0,"name"]' } });
  expect(config.Fields).toEqual([{ name: 'name' }]);
});

it.each([
  ['json', 'none'],
  ['text', 'copy'],
] as const)('sets the drop effect of a dragged key on a %s field to %s', async (kind, effect) => {
  open({ key: 'Headers', label: 'Headers', kind }, {});
  const dataTransfer = { types: ['application/x-reef-path'], dropEffect: 'copy' };
  await fireEvent.dragOver(screen.getByLabelText('Headers'), { dataTransfer });
  expect(dataTransfer.dropEffect).toBe(effect);
});

it.each(['password', 'textarea'] as const)('shows a stored secret in a %s field as empty', async (kind) => {
  const config = open({ key: 'Key', label: 'Key', kind }, { Key: '[SECRET]' });
  const input = screen.getByLabelText<HTMLInputElement>('Key');
  expect([input.value, input.placeholder, config.Key]).toEqual(['', 'Stored. Type to replace it.', '[SECRET]']);
  await fireEvent.input(input, { target: { value: 'new' } });
  expect(config.Key).toBe('new');
});

it('shows a stored value in a table row as empty', () => {
  const columns: CatalogField[] = [
    { key: 'name', label: 'Name', kind: 'text' },
    { key: 'value', label: 'Value', kind: 'text' },
  ];
  open({ key: 'Headers', label: 'Headers', kind: 'table', columns }, { Headers: [{ name: 'X-Api-Key', value: '[SECRET]' }] });
  const input = screen.getByLabelText<HTMLInputElement>('Value');
  expect([input.value, input.placeholder]).toEqual(['', 'Stored']);
});

it('keeps stored JSON values while other text changes', async () => {
  const config = open({ key: 'Headers', label: 'Headers', kind: 'json' }, { Headers: { 'X-Api-Key': '[SECRET]' } });
  const input = screen.getByRole<HTMLTextAreaElement>('textbox');
  expect(JSON.parse(input.value)).toEqual({ 'X-Api-Key': '' });
  await fireEvent.input(input, { target: { value: '{"X-Api-Key":"",' } });
  await fireEvent.input(input, { target: { value: '{"X-Api-Key":"","X-New":"1"}' } });
  expect(config.Headers).toEqual({ 'X-Api-Key': '[SECRET]', 'X-New': '1' });
});
