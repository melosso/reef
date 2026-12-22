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
