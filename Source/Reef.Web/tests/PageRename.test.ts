import { fireEvent, render, screen } from '@testing-library/svelte';
import { createRawSnippet } from 'svelte';
import { describe, expect, it, vi } from 'vitest';
import Page from '../src/components/Page.svelte';

vi.hoisted(() => {
  window.matchMedia ??= () => ({ matches: false, addEventListener: () => {}, removeEventListener: () => {} }) as unknown as MediaQueryList;
});

const children = createRawSnippet(() => ({ render: () => '<div></div>' }));

function renderPage(onrename: (name: string) => void) {
  render(Page, {
    props: {
      bar: true,
      crumbs: [
        { label: 'Profiles', href: '/profiles' },
        { label: 'Orders', onrename },
      ],
      children,
    },
  });
}

it('marks the name while the workflow runs', async () => {
  const props = (running: boolean) => ({ bar: true, crumbs: [{ label: 'Orders', running, onrename: () => {} }], children });
  const { rerender } = render(Page, { props: props(true) });
  expect(screen.getByRole('img', { name: 'Running' })).toBeTruthy();
  await rerender(props(false));
  expect(screen.queryByRole('img', { name: 'Running' })).toBeNull();
});

describe('breadcrumb rename', () => {
  it('renames on double click and enter', async () => {
    const onrename = vi.fn();
    renderPage(onrename);

    await fireEvent.dblClick(screen.getByText('Orders'));
    const input = screen.getByLabelText<HTMLInputElement>('Name');
    await fireEvent.input(input, { target: { value: 'Invoices' } });
    await fireEvent.keyDown(input, { key: 'Enter' });

    expect(onrename).toHaveBeenCalledExactlyOnceWith('Invoices');
    expect(screen.queryByLabelText('Name')).toBeNull();
  });

  it.each(['Enter', ' ', 'F2'])('opens with the %s key', async (key) => {
    renderPage(vi.fn());
    await fireEvent.keyDown(screen.getByText('Orders'), { key });
    expect(screen.getByLabelText('Name')).toBeTruthy();
    expect(document.title).toBe('Orders · Reef');
  });

  it('keeps the name on escape', async () => {
    const onrename = vi.fn();
    renderPage(onrename);

    await fireEvent.dblClick(screen.getByText('Orders'));
    const input = screen.getByLabelText<HTMLInputElement>('Name');
    await fireEvent.input(input, { target: { value: 'Invoices' } });
    await fireEvent.keyDown(input, { key: 'Escape' });

    expect(onrename).not.toHaveBeenCalled();
  });
});
