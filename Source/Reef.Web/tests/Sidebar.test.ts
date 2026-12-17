import { fireEvent, render, screen } from '@testing-library/svelte';
import { afterEach, describe, expect, it, vi } from 'vitest';
import Sidebar from '../src/components/Sidebar.svelte';

describe('sidebar', () => {
  afterEach(() => {
    localStorage.clear();
    vi.unstubAllGlobals();
  });

  it('collapses on any page and remembers the choice', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => new Response('{"count":0}', { headers: { 'Content-Type': 'application/json' } })),
    );
    const { container, unmount } = render(Sidebar);
    expect(container.querySelector('.side')?.classList.contains('rail')).toBe(false);

    await fireEvent.click(screen.getByRole('button', { name: 'Collapse sidebar' }));

    expect(container.querySelector('.side')?.classList.contains('rail')).toBe(true);
    unmount();
    const again = render(Sidebar);
    expect(again.container.querySelector('.side')?.classList.contains('rail')).toBe(true);
    expect(screen.getByRole('button', { name: 'Expand sidebar' })).toBeTruthy();
  });
});
