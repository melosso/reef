import { render } from '@testing-library/svelte';
import { Position } from '@xyflow/svelte';
import { expect, it, vi } from 'vitest';
import WorkflowEdgeLine from '../src/workflow/WorkflowEdgeLine.svelte';

vi.mock('@xyflow/svelte', async (original) => ({ ...(await original<object>()), BaseEdge: () => {}, EdgeLabel: () => {} }));

const show = (arrived?: number) =>
  render(WorkflowEdgeLine, {
    props: {
      id: 'e',
      type: 'line',
      source: 'a',
      target: 'b',
      sourceX: 0,
      sourceY: 0,
      targetX: 200,
      targetY: 80,
      sourcePosition: Position.Right,
      targetPosition: Position.Left,
      data: { insert: vi.fn(), remove: vi.fn(), rows: '', readonly: false, trace: { node: null }, arrived },
    },
  }).container.querySelector<SVGElement>('.dot');

it('moves a dot along the edge when rows arrive', () => {
  const dot = show(80)!;
  expect(dot.style.getPropertyValue('--lap-delay')).toBe('80ms');
  expect(dot.getAttribute('style')).toContain('path("M');
});

it('shows no dot on an edge at rest', () => {
  expect(show()).toBeNull();
});
