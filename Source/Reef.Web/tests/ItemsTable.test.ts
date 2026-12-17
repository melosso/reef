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

  it('switches to json', async () => {
    const { container } = render(ItemsTable, { outputs: { main: sample }, empty: '' });
    await fireEvent.click(screen.getByRole('button', { name: 'JSON' }));
    expect(container.querySelector('pre')?.textContent).toContain('"nat": "GB"');
  });
});
