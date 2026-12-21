import { expect, it } from 'vitest';
import { executionReport } from '../src/workflow/executionReport';

const workflow = {
  id: '01MABRHDARTS3STH3ANXE8SXKE',
  name: 'secret-name',
  version: 3,
  active: true,
  maxPasses: 100,
  nodes: [
    { id: 'secret-start', type: 'manual', x: 0, y: 0, config: {} },
    { id: 'secret-check', name: 'secret-label', type: 'command', x: 300, y: 0, config: { sql: 'SELECT secret', token: 'secret' } },
    { id: 'secret-end', type: 'secret-custom', disabled: true, x: 600, y: 0, config: {} },
  ],
  edges: [{ from: 'secret-start', fromPort: 'secret-case', to: 'secret-check', toPort: 'secret-port' }],
};

const step = {
  id: 'secret-pass',
  nodeId: 'secret-check',
  startedAt: '2026-01-01T10:00:00Z',
  completedAt: '2026-01-01T10:00:00.045Z',
  iteration: 1,
  status: 'Failed',
  rowCount: 2,
  errorMessage: "SQLite Error 19: 'CHECK constraint failed: secret'.",
  inputSampleJson: 'secret-input',
  outputSampleJson: 'secret-output',
};

const run = {
  ...step,
  id: '01MABRHDB5G3DD25683819N9HN',
  workflowId: workflow.id,
  workflowVersion: 3,
  workflowName: workflow.name,
  triggerNodeId: 'secret-start',
  nodes: [
    { ...step, status: 'Warning', errorMessage: 'secret-message' },
    { ...step, iteration: 2 },
  ],
};

it('links failures and repeated steps to anonymized graph nodes without exposing user content', () => {
  const json = executionReport(workflow, run, false, ['manual', 'command']);
  expect(json).not.toContain('secret');
  expect(JSON.parse(json)).toMatchObject({
    workflowId: workflow.id,
    executionId: run.id,
    trigger: 1,
    graph: {
      nodes: [{ id: 1 }, { id: 2, type: 'command' }, { id: 3, type: 'unknown', disabled: true }],
      edges: [{ from: 1, to: 2 }],
    },
    status: 'Failed',
    error: 'SQLite CHECK constraint failed',
    steps: [
      { node: 2, iteration: 1, status: 'Warning', error: 'Details withheld' },
      { node: 2, iteration: 2, rows: 2, durationMs: 45, error: 'SQLite CHECK constraint failed' },
    ],
  });
});

it.each([
  [true, 3],
  [false, 4],
] as const)('keeps the trace without attaching a different graph', (dirty, version) => {
  const json = executionReport({ ...workflow, version }, run, dirty, ['manual', 'command']);
  expect(JSON.parse(json)).toMatchObject({ graph: null, steps: [{ node: 2 }, { node: 2 }] });
});
