import { expect, it } from 'vitest';
import type { Workflow } from '../src/models/Workflow';
import type { WorkflowExecution } from '../src/models/WorkflowExecution';
import { knownResults, printsOf, withTest } from '../src/workflow/stepTests';

const sample = (id: number, files: unknown[] = []) => ({ main: { columns: [], items: id ? [{ id }] : [], files, total: 1 } }) as never;
const flow = (url: string) =>
  ({
    name: '',
    nodes: [
      { id: 'api', type: 'fetch', x: 0, y: 0, config: { url } },
      { id: 'split', type: 'splitout', x: 0, y: 0, config: {} },
    ],
    edges: [{ from: 'api', fromPort: 'main', to: 'split', toPort: 'main' }],
  }) as unknown as Workflow;
const run = {
  nodes: ['api', 'split'].map((nodeId) => ({ nodeId, status: 'Success', outputSampleJson: JSON.stringify(sample(1)) })),
} as unknown as WorkflowExecution;

it('marks steps edited since the run', () => {
  const ran = printsOf(flow('a'));
  expect(knownResults(flow('a'), run, ran, {})).toEqual({
    results: { api: { main: [{ id: 1 }] }, split: { main: [{ id: 1 }] } },
    changed: [],
  });
  expect(knownResults(flow('b'), run, ran, {}).changed).toEqual(['api']);
  expect(knownResults(flow('a'), run, null, {}).changed).toEqual(['api', 'split']);
});

it('marks a step older than the test before it', () => {
  const ran = printsOf(flow('a'));
  const tests = withTest({}, printsOf(flow('b')), { api: { outputs: sample(2) } });
  const known = knownResults(flow('b'), run, ran, tests);
  expect(known.results.api).toEqual({ main: [{ id: 2 }] });
  expect(known.changed).toEqual(['split']);
  expect(knownResults(flow('b'), run, ran, withTest(tests, printsOf(flow('b')), { split: { outputs: sample(3) } })).changed).toEqual([]);
});

it('leaves out a result with only files', () => {
  const tests = withTest({}, printsOf(flow('a')), { api: { outputs: sample(0, [{ name: 'a.csv' }]) } });
  expect(knownResults(flow('a'), null, null, tests).results).toEqual({});
});
