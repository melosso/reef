import { fireEvent, render, screen } from '@testing-library/svelte';
import { describe, expect, it } from 'vitest';
import ItemsTable from '../src/workflow/ItemsTable.svelte';
import type { ItemsSample } from '../src/models/ItemsSample';

const sample: ItemsSample = { columns: [], items: [{ id: 1 }, { id: 2, nat: 'GB' }], files: [], total: 2 };

describe('items table', () => {
  it('shows keys from every item', () => {
    render(ItemsTable, { outputs: { main: sample }, empty: '' });
    expect(screen.getByRole('columnheader', { name: 'nat' })).toBeTruthy();
  });

  it('shows nested values as key value lines', () => {
    const nested: ItemsSample = {
      columns: [],
      items: [{ name: { title: 'Mr', first: 'Alex' }, tags: ['a', 'b'], deep: { a: { b: 1 } } }],
      files: [],
      total: 1,
    };
    render(ItemsTable, { outputs: { main: nested }, empty: '' });
    const cells = screen.getAllByRole('cell').map((c) => c.textContent);
    expect(cells).toEqual(['title: Mr\nfirst: Alex', '0: a\n1: b', 'a\n  b: 1']);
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
