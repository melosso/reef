import { describe, expect, it } from 'vitest';
import type { Workflow } from '../src/models/Workflow';
import { clipOf, pasteClip, readClip } from '../src/workflow/clipboard';

const doc = (): Workflow => ({
  name: 'w',
  active: false,
  maxPasses: 1000,
  nodes: [
    { id: 'start', type: 'manual', x: 0, y: 0, config: {} },
    { id: 'query1', type: 'query', x: 240, y: 0, config: { Query: 'SELECT 1' } },
  ],
  edges: [{ from: 'start', fromPort: 'main', to: 'query1', toPort: 'main' }],
});

describe('workflow clipboard', () => {
  it('pastes a copy with new ids and its inner edges', () => {
    const w = doc();
    const clip = readClip(JSON.stringify(clipOf(w, ['start', 'query1'], [])))!;
    const pasted = pasteClip(w, clip, { x: 400, y: 400 }, () => true);
    expect(pasted.nodes.map((n) => n.id)).toEqual(['manual1', 'query2']);
    expect(pasted.nodes[1]).toMatchObject({ x: 640, y: 400, config: { Query: 'SELECT 1' } });
    expect(w.edges.at(-1)).toEqual({ from: 'manual1', fromPort: 'main', to: 'query2', toPort: 'main' });
  });

  it('pastes an exported workflow file and skips unknown steps', () => {
    const file = JSON.stringify({
      name: 'Digest',
      nodes: [
        { id: 'schedule', type: 'schedule', x: 0, y: 200, config: {} },
        { id: 'search', type: 'fetch', x: 220, y: 200, config: {} },
        { id: 'columns', type: 'mapping', x: 440, y: 200, config: {} },
      ],
      edges: [
        { from: 'schedule', to: 'search' },
        { from: 'search', to: 'columns' },
      ],
    });
    const clip = readClip(file)!;
    const w: Workflow = { ...doc(), nodes: [], edges: [] };
    const pasted = pasteClip(w, clip, { x: 0, y: 0 }, (t) => t !== 'fetch');
    expect(pasted.skipped).toBe(1);
    expect(w.nodes.length).toBe(clip.nodes.length - 1);
    expect(w.edges.every((e) => e.from !== 'search' && e.to !== 'search')).toBe(true);
  });

  it('ignores text that is not a workflow', () => {
    expect(readClip('hello')).toBeNull();
    expect(readClip('{"a":1}')).toBeNull();
  });
});
