import { fireEvent, render, screen } from '@testing-library/svelte';
import { describe, expect, it, vi } from 'vitest';
import ItemsTable from '../src/workflow/ItemsTable.svelte';
import type { ItemsSample } from '../src/models/ItemsSample';

const sample: ItemsSample = { columns: [], items: [{ id: 1 }, { id: 2, nat: 'GB' }], files: [], total: 2 };

describe('items table', () => {
  it('shows keys from every item', () => {
    render(ItemsTable, { outputs: { main: sample }, empty: '' });
    expect(screen.getByRole('columnheader', { name: 'nat' })).toBeTruthy();
  });

  it('shows nested values as a tree and labels empty values', () => {
    const nested: ItemsSample = {
      columns: [],
      items: [{ name: { title: 'Mr' }, deep: { a: [{ b: 1, c: [] }] }, incidents: [], meta: {}, note: '', gone: null }],
      files: [],
      total: 1,
    };
    render(ItemsTable, { outputs: { main: nested }, empty: '' });
    const cells = screen.getAllByRole('cell').map((c) => c.textContent?.replace(/\s+/g, ' ').trim());
    expect(cells).toEqual(['title: Mr', 'a0b: 1c: [empty array]', '[empty array]', '{empty object}', 'empty', 'null']);
  });

  it('shows the first 100 entries of a long list until asked for all', async () => {
    const long: ItemsSample = { ...sample, items: [{ list: Array.from({ length: 150 }, (_, i) => i) }], total: 1 };
    render(ItemsTable, { outputs: { main: long }, empty: '' });
    expect(screen.getAllByRole('listitem')).toHaveLength(100);
    await fireEvent.click(screen.getByRole('button', { name: 'Show 50 more' }));
    expect(screen.getAllByRole('listitem')).toHaveLength(150);
  });

  it('offers to split only list columns', async () => {
    const onsplit = vi.fn();
    const lists: ItemsSample = { ...sample, items: [{ monitors: [{ name: 'blog' }], incidents: [], tz: 'UTC' }], total: 1 };
    render(ItemsTable, { outputs: { main: lists }, empty: '', onsplit });
    expect(screen.getAllByRole('button', { name: /^Split/ })).toHaveLength(1);
    await fireEvent.click(screen.getByRole('button', { name: 'Split monitors into rows' }));
    expect(onsplit).toHaveBeenCalledExactlyOnceWith('monitors', 'main');
  });

  it('drags a nested key as an expression', async () => {
    const nested: ItemsSample = { ...sample, items: [{ monitors: [{ 'up time': 100 }] }], total: 1 };
    render(ItemsTable, { outputs: { main: nested }, empty: '', mappable: true });
    const setData = vi.fn();
    await fireEvent.dragStart(screen.getByText('up time'), { dataTransfer: { setData } });
    expect(setData).toHaveBeenCalledWith('text/plain', "{{ json.monitors[0]['up time'] }}");
  });

  it('shows how a step sorted its rows and opens the first group with rows', async () => {
    const none: ItemsSample = { columns: [], items: [], files: [], total: 0 };
    const main = { ...none, files: [{ path: 'carts.json', name: 'carts.json', size: 1, mimeType: 'application/json' }] };
    render(ItemsTable, { outputs: { main: { ...main, groups: { new: none, changed: none, unchanged: sample } } }, empty: '' });
    expect(screen.getAllByRole('tab').map((t) => t.textContent?.trim())).toEqual(['new 0', 'changed 0', 'unchanged 2']);
    expect(screen.getByRole('tab', { selected: true }).textContent).toContain('unchanged');
    expect(screen.getAllByRole('cell')).toHaveLength(4);
    expect(screen.queryByText('carts.json')).toBeNull();
  });

  it('separates the shown rows from the total', () => {
    const { container } = render(ItemsTable, { outputs: { main: { ...sample, total: 200 } }, empty: '' });
    expect(container.textContent?.replace(/\s+/g, ' ')).toContain('First 2 of 200 rows');
  });

  it('switches to json', async () => {
    const { container } = render(ItemsTable, { outputs: { main: sample }, empty: '' });
    await fireEvent.click(screen.getByRole('button', { name: 'JSON' }));
    expect(container.querySelector('pre')?.textContent).toContain('"nat": "GB"');
  });

  it('moves between outputs with arrow keys', async () => {
    render(ItemsTable, { outputs: { true: sample, false: sample }, empty: '' });
    const [first, second] = screen.getAllByRole('tab');
    first.focus();
    await fireEvent.keyDown(first, { key: 'ArrowRight' });
    expect(second.getAttribute('aria-selected')).toBe('true');
    expect(document.activeElement).toBe(second);
  });
});
