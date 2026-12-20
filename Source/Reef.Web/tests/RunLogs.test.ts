import { fireEvent, render, screen } from '@testing-library/svelte';
import { describe, expect, it, vi } from 'vitest';
import type { ItemsSample } from '../src/models/ItemsSample';
import type { NodeRun } from '../src/models/NodeRun';
import RunLogs from '../src/workflow/RunLogs.svelte';

const startedAt = '2026-12-20T08:00:00Z';
const rows: ItemsSample = { columns: [], items: [{ company: 'Acme' }], files: [], total: 1 };
const rendered: ItemsSample = {
  ...rows,
  files: [{ path: '/tmp/render.xml', name: 'render.xml', size: 101, mimeType: 'application/xml' }],
};
function step(id: string, output: ItemsSample, input?: ItemsSample): NodeRun {
  return {
    id,
    nodeId: id,
    startedAt,
    iteration: 0,
    status: 'Success',
    rowCount: output.total,
    inputSampleJson: input && JSON.stringify({ main: input }),
    outputSampleJson: JSON.stringify({ main: output }),
  };
}

function logs(nodes: NodeRun[]) {
  return render(RunLogs, {
    run: {
      id: 'run',
      workflowId: 'ledger',
      workflowVersion: 1,
      startedAt,
      triggerNodeId: 'manual',
      status: nodes.some((n) => n.status === 'Failed') ? 'Failed' : 'Success',
      nodes,
    },
    pinned: false,
    open: true,
    height: 300,
    focus: null,
    iconOf: () => 'play',
    typeOf: (id) => id,
    titleOf: (id) => id,
    onselect: vi.fn(),
    onlatest: vi.fn(),
  });
}

describe('workflow logs', () => {
  it('shows the data produced at each step and reserves combined totals for the final output', async () => {
    const preview = '<ledger><script>example</script></ledger>';
    const { container } = logs([
      step('manual', { ...rows, total: 0, items: [] }),
      step('query', rows),
      step('ledger', { ...rendered, nodeType: 'template', activity: { kind: 'rendered', count: 1, preview, truncated: true } }, rows),
      step('destination', { ...rendered, files: [{ ...rendered.files[0], name: 'saved.xml' }] }, rendered),
      { ...step('unused', rows), status: 'Skipped', outputSampleJson: null },
    ]);
    expect(screen.getByText('Delivered · 1 row, 1 file')).toBeTruthy();
    expect(screen.getByText('saved.xml')).toBeTruthy();
    expect(screen.queryByRole('table')).toBeNull();

    await fireEvent.click(screen.getByText('ledger', { selector: '.name' }));
    expect(screen.getByText('Rendered 1 file')).toBeTruthy();
    expect(screen.getByText('render.xml')).toBeTruthy();
    expect(screen.getByText('Preview (truncated)')).toBeTruthy();
    expect(container.querySelector('pre')?.textContent).toBe(preview);
    expect(container.querySelector('script')).toBeNull();
    expect(screen.queryByText('Acme')).toBeNull();
    expect(container.textContent).not.toContain('1 row, 1 file');
    await fireEvent.click(screen.getByRole('button', { name: 'Input' }));
    expect(screen.getByText('Acme')).toBeTruthy();
    expect(screen.queryByText('render.xml')).toBeNull();

    await fireEvent.click(screen.getByText('query', { selector: '.name' }));
    expect(screen.getByRole('cell', { name: 'Acme' })).toBeTruthy();
    expect(container.querySelector('.detail p')?.textContent?.trim()).toBe('1 row read');
    await fireEvent.click(screen.getByText('manual', { selector: '.name' }));
    expect(screen.getByText('Started manually')).toBeTruthy();
  });

  it('uses the editor type for older runs without inventing a preview', async () => {
    logs([step('template', rendered, rows), { ...step('save', rows), status: 'Failed', outputSampleJson: null }]);
    expect(screen.getByText('No output')).toBeTruthy();
    await fireEvent.click(screen.getByText('template', { selector: '.name' }));
    expect(screen.getByText('Rendered 1 file')).toBeTruthy();
    expect(screen.queryByText('Preview')).toBeNull();
    expect(screen.queryByText('Acme')).toBeNull();
  });

  it('reports the actual number sent even when the step forwards more rows', () => {
    logs([step('email', { ...rows, total: 3, activity: { kind: 'sent', count: 2 } }, rows)]);
    expect(screen.getByText('Sent 2 emails')).toBeTruthy();
    expect(screen.queryByRole('table')).toBeNull();
  });

  it('opens the step that wrote only part of its rows and marks it as a warning', () => {
    logs([step('query', rows), { ...step('write', rows), status: 'Warning', errorMessage: '1 rows were not written' }, step('mail', rows)]);
    expect(screen.getByRole('button', { name: '1 rows were not written' }).className).toContain('warn');
    expect(screen.getAllByText('Warning')).not.toHaveLength(0);
  });
});
