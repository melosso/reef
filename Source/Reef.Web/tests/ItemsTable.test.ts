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
