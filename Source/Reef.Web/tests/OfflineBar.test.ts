import { render, screen } from '@testing-library/svelte';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { flushSync } from 'svelte';
import OfflineBar from '../src/components/OfflineBar.svelte';
import { markOffline, markOnline } from '../src/lib/connectivity.svelte';

describe('offline bar', () => {
  beforeEach(() => {
    vi.useFakeTimers();
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(null, { status: 503 })));
  });

  afterEach(() => {
    markOnline();
    vi.runAllTimers();
    vi.unstubAllGlobals();
    vi.useRealTimers();
  });

  it('shows while the API is unreachable and clears after recovery', () => {
    render(OfflineBar);
    expect(screen.getByRole('status').textContent?.trim()).toBe('');

    markOffline();
    flushSync();
    expect(screen.getByRole('status').textContent).toContain('Unable to reach automation service');
    expect(screen.getByRole('button', { name: 'Retry' })).toBeTruthy();

    markOnline();
    flushSync();
    expect(screen.getByRole('status').textContent).toContain('Back online');

    vi.advanceTimersByTime(2000);
    flushSync();
    expect(screen.getByRole('status').textContent?.trim()).toBe('');
  });
});
