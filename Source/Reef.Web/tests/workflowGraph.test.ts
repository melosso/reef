import { describe, expect, it } from 'vitest';
import type { NodeRun } from '../src/models/NodeRun';
import type { Workflow } from '../src/models/Workflow';
import type { WorkflowNodeDefinition } from '../src/models/WorkflowNodeDefinition';
import {
  arrivals,
  carriedRows,
  History,
  isTool,
  nextId,
  openEnd,
  outputsOf,
  stepKind,
  stepTitle,
  portsHeight,
  tidy,
} from '../src/workflow/graph';

const workflow = (ids: string[]): Workflow => ({
  name: 'w',
  active: false,
  maxPasses: 1000,
  nodes: ids.map((id) => ({ id, type: 'query', x: 0, y: 0, config: {} })),
  edges: [],
});

describe('workflow graph helpers', () => {
  it('marks a paused approval as waiting until it succeeds', () => {
    expect(stepKind('Waiting')).toBe('warn');
    expect(stepKind('Success')).toBe('ok');
  });

  it('returns switch outputs from its cases and fallback', () => {
    const def = { type: 'switch', outputs: ['fallback'], fields: [] } as unknown as WorkflowNodeDefinition;
    expect(outputsOf(def, { Cases: [{ Value: 'north' }, { Value: '' }, { Value: 'north' }] })).toEqual(['north', 'fallback']);
  });

  it('adds an error output only when the step sends errors there', () => {
    const def = { type: 'fetch', outputs: ['main'], fields: [{ key: 'OnError' }] } as unknown as WorkflowNodeDefinition;
    expect(outputsOf(def, { OnError: 'ErrorOutput' })).toEqual(['main', 'error']);
    const cases = { type: 'switch', outputs: ['fallback'], fields: [{ key: 'OnError' }] } as unknown as WorkflowNodeDefinition;
    expect(outputsOf(cases, { OnError: 'ErrorOutput', Cases: [{ Value: 'a' }] })).toEqual(['a', 'fallback', 'error']);
    expect(outputsOf(def, { OnError: 'Continue' })).toEqual(['main']);
  });

  it('continues from the selected step, or from the only open end', () => {
    const def = { type: 'query', outputs: ['main'], fields: [{ key: 'OnError' }] } as unknown as WorkflowNodeDefinition;
    const chain = workflow(['a', 'b']);
    expect(openEnd(chain, () => def, null)).toBeNull();
    expect(openEnd(chain, () => def, 'a')).toEqual({ node: 'a', port: 'main' });
    chain.edges = [{ from: 'a', fromPort: 'main', to: 'b', toPort: 'main' }];
    chain.nodes[0].config.OnError = 'ErrorOutput';
    expect(openEnd(chain, () => def, null)).toEqual({ node: 'b', port: 'main' });
    expect(openEnd(chain, () => def, 'a')).toEqual({ node: 'b', port: 'main' });
  });

  it('connects a new step to the main output of an agent and never to a tool', () => {
    const flow = workflow(['agent', 'tool']);
    flow.nodes[0].type = 'agent';
    flow.edges = [{ from: 'agent', fromPort: 'tools', to: 'tool', toPort: 'main' }];
    const def = { fields: [], outputs: ['main'] } as unknown as WorkflowNodeDefinition;
    const agent = { fields: [], outputs: ['main', 'tools'] } as unknown as WorkflowNodeDefinition;
    const find = (type: string) => (type === 'agent' ? agent : def);
    expect(isTool(flow, 'tool')).toBe(true);
    expect(openEnd(flow, find, 'tool')).toEqual({ node: 'agent', port: 'main' });
  });

  it('picks the first free id for a node type', () => {
    expect(nextId('query', workflow(['query1', 'query2']))).toBe('query3');
  });

  it('undoes and redoes snapshots and merges edits with the same key', () => {
    const history = new History();
    history.record('a', 'field');
    history.record('a b', 'field');
    const undone = history.undo('a b c')!;
    expect(undone).toBe('a');
    expect(history.canUndo).toBe(false);
    expect(history.redo(undone)).toBe('a b c');
  });

  it('tidies steps into rank columns and wraps long chains into rows', () => {
    const ids = Array.from({ length: 10 }, (_, i) => `s${i}`);
    const chain = workflow(ids);
    chain.edges = ids.slice(1).map((id, i) => ({ from: ids[i], fromPort: 'main', to: id, toPort: 'main' }));
    chain.edges.push({ from: 's9', fromPort: 'main', to: 's2', toPort: 'main' });
    tidy(chain);
    const at = (id: string) => chain.nodes.find((n) => n.id === id)!;
    expect([at('s0').x, at('s1').x, at('s7').x]).toEqual([0, 300, 2100]);
    expect(at('s8').x).toBe(0);
    expect(at('s8').y).toBeGreaterThan(at('s7').y);

    const branch = workflow(['a', 'b', 'c']);
    branch.edges = [
      { from: 'a', fromPort: 'main', to: 'b', toPort: 'main' },
      { from: 'a', fromPort: 'main', to: 'c', toPort: 'main' },
    ];
    tidy(branch);
    expect(branch.nodes.map((n) => [n.x, n.y])).toEqual([
      [0, 0],
      [300, 0],
      [300, 160],
    ]);

    tidy(branch, (n) => (n.id === 'b' ? portsHeight(9) : 0));
    expect(branch.nodes[2].y).toBe(240);
  });

  it('numbers unnamed steps that share a type', () => {
    const w = workflow(['a', 'b', 'c']);
    w.nodes[1].name = 'Orders';
    expect(w.nodes.map((n) => stepTitle(w, n, 'Query'))).toEqual(['Query 1', 'Orders', 'Query 2']);
    expect(stepTitle(workflow(['x']), workflow(['x']).nodes[0], 'Query')).toBe('Query');
  });

  it('replays only steps that ended between two polls, in run order', () => {
    const step = (nodeId: string, status: string) => ({ nodeId, status }) as NodeRun;
    const before = [step('start', 'Success'), step('a', 'Running')];
    const after = [
      step('start', 'Success'),
      step('a', 'Success'),
      step('b', 'Success'),
      step('off', 'Skipped'),
      step('c', 'Failed'),
      step('d', 'Running'),
    ];
    expect(arrivals(before, after)).toEqual({ b: 0, c: 80 });
  });

  it('marks an edge as carrying rows only for a branch that received rows', () => {
    const sample = JSON.stringify({ true: { total: 2, items: [] }, false: { total: 0, items: [] } });
    const runs = [
      { nodeId: 'start', status: 'Success' },
      { nodeId: 'big', status: 'Success', outputSampleJson: sample },
    ] as NodeRun[];
    const edge = (from: string, fromPort: string) => ({ from, fromPort, to: 'next', toPort: 'main' });
    expect(carriedRows(runs, edge('big', 'true'), false)).toBe(true);
    expect(carriedRows(runs, edge('big', 'false'), false)).toBe(false);
    expect(carriedRows(runs, edge('start', 'main'), true)).toBe(true);
    expect(carriedRows(runs, edge('other', 'main'), true)).toBe(false);
  });
});
