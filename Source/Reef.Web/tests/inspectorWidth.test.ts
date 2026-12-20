import { fireEvent, render, screen } from '@testing-library/svelte';
import { afterEach, describe, expect, it, vi } from 'vitest';
import InspectorGrip from '../src/workflow/InspectorGrip.svelte';
import { fitInspector, loadInspectorWidth, saveInspectorWidth } from '../src/workflow/inspectorWidth';

describe('inspector width', () => {
  afterEach(() => localStorage.clear());

  it('keeps room for the canvas and never gets too narrow', () => {
    expect(fitInspector(600, 1400)).toBe(600);
    expect(fitInspector(1300, 1400)).toBe(1000);
    expect(fitInspector(100, 1400)).toBe(360);
    expect(fitInspector(600, 700)).toBe(360);
  });

  it('remembers the width until it is reset', () => {
    saveInspectorWidth(640);
    expect(loadInspectorWidth()).toBe(640);
    saveInspectorWidth(null);
    expect(loadInspectorWidth()).toBeNull();
  });

  it('resizes with the arrow keys and resets on double-click', async () => {
    const onresize = vi.fn();
    render(InspectorGrip, { onresize });
    const grip = screen.getByRole('button', { name: 'Resize panel' });
    vi.spyOn(grip.parentElement!, 'offsetWidth', 'get').mockReturnValue(420);

    await fireEvent.keyDown(grip, { key: 'ArrowLeft' });
    await fireEvent.keyDown(grip, { key: 'ArrowRight' });
    await fireEvent.dblClick(grip);

    expect(onresize.mock.calls).toEqual([[444], [396], [null]]);
  });
});
