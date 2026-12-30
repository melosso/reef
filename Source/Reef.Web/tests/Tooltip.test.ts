import { fireEvent, render, screen } from '@testing-library/svelte';
import { createRawSnippet } from 'svelte';
import * as floating from '@floating-ui/dom';
import { expect, it, vi } from 'vitest';
import Field from '../src/components/Field.svelte';
import { tooltip } from '../src/lib/tooltip';

vi.mock('@floating-ui/dom', { spy: true });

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

it('follows the pointer on an element wider than the tooltip', async () => {
  const node = document.createElement('label');
  document.body.append(node);
  node.getBoundingClientRect = () => new DOMRect(0, 200, 600, 40);
  const detach = tooltip(() => 'Hint')(node);
  const position = vi.spyOn(floating, 'computePosition');
  const anchorX = () => (position.mock.lastCall![0] as Element).getBoundingClientRect().x;
  await fireEvent.mouseEnter(node, { clientX: 500 });
  expect(anchorX()).toBe(500);
  await fireEvent.mouseMove(node, { clientX: 420 });
  expect(anchorX()).toBe(420);
  await fireEvent.mouseLeave(node);
  await fireEvent.focusIn(node);
  expect(position.mock.lastCall![0]).toBe(node);
  if (detach) detach();
  node.remove();
});
