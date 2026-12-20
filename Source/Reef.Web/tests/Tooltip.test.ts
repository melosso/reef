import { fireEvent, render, screen } from '@testing-library/svelte';
import { createRawSnippet } from 'svelte';
import { expect, it } from 'vitest';
import Field from '../src/components/Field.svelte';

it('updates an open tooltip and hides it when the text clears', async () => {
  const children = createRawSnippet(() => ({ render: () => '<input id="name">' }));
  const { rerender } = render(Field, { id: 'name', label: 'Name', error: 'Required', children });
  await fireEvent.mouseEnter(screen.getByText('Name'));
  const tip = document.getElementById('reef-tip')!;
  expect(tip.textContent).toBe('Required');
  await rerender({ error: 'Too long' });
  expect(tip.textContent).toBe('Too long');
  expect(tip.hidden).toBe(false);
  await rerender({ error: undefined });
  expect(tip.hidden).toBe(true);
});
