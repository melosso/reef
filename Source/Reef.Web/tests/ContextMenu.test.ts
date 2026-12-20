import { fireEvent, render, screen } from '@testing-library/svelte';
import { expect, it, vi } from 'vitest';
import ContextMenu from '../src/components/ContextMenu.svelte';
import { rightClick } from '../src/workflow/rightClick';

it('moves with the arrow keys past disabled items, runs an item and closes', async () => {
  const run = vi.fn();
  const { component } = render(ContextMenu, { label: 'Canvas' });
  const open = () =>
    component.show({ x: 10, y: 10 }, [
      [
        { label: 'Open', run },
        { label: 'Paste', disabled: true, run: vi.fn() },
      ],
      [{ label: 'Delete', run: vi.fn() }],
    ]);
  await open();

  const menu = screen.getByRole('menu', { hidden: true });
  await fireEvent.keyDown(menu, { key: 'ArrowUp' });
  expect(document.activeElement?.textContent).toContain('Delete');
  await fireEvent.keyDown(menu, { key: 'ArrowDown' });
  expect(document.activeElement?.textContent).toContain('Open');
  await fireEvent.click(screen.getByText('Open'));
  expect(run).toHaveBeenCalledOnce();
  expect(screen.queryByRole('menuitem', { hidden: true })).toBeNull();

  await open();
  await fireEvent.keyDown(menu, { key: 'Escape' });
  expect(screen.queryByRole('menuitem', { hidden: true })).toBeNull();
});

it('opens on a right click but not after a right drag or in a text field', () => {
  document.body.innerHTML = '<div id="canvas"><p></p><input></div>';
  const canvas = document.getElementById('canvas')!;
  const open = vi.fn(() => true);
  const action = rightClick(canvas, open);
  const press = (target: Element, dx: number) => {
    const at = { button: 2, bubbles: true, clientX: 10, clientY: 10 };
    target.dispatchEvent(new MouseEvent('pointerdown', at));
    target.dispatchEvent(new MouseEvent('pointerup', { ...at, clientX: 10 + dx }));
  };
  press(canvas.querySelector('p')!, 60);
  press(canvas.querySelector('input')!, 0);
  expect(open).not.toHaveBeenCalled();
  press(canvas.querySelector('p')!, 1);
  expect(open).toHaveBeenCalledOnce();
  action.destroy();
});
