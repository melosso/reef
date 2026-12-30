import type { ItemsSample } from '../models/ItemsSample';
import type { StepTest } from '../models/StepTest';
import type { Workflow } from '../models/Workflow';
import type { WorkflowExecution } from '../models/WorkflowExecution';
import { lastPass, samples } from './graph';

type Tests = Record<string, StepTest>;
export type Prints = Record<string, string>;

// Two equal prints mean that the step has the same settings and connections
export function printsOf(workflow: Workflow): Prints {
  return Object.fromEntries(
    workflow.nodes.map((n) => {
      const incoming = workflow.edges.filter((e) => e.to === n.id).map((e) => [e.from, e.fromPort, e.toPort].join(':'));
      return [n.id, JSON.stringify([n.type, !!n.disabled, n.config, incoming.sort()])];
    }),
  );
}

// The rows each step gave last and the steps edited since then
export function knownResults(workflow: Workflow, run: WorkflowExecution | null, ran: Prints | null, tests: Tests) {
  const now = printsOf(workflow);
  const results: Record<string, Record<string, unknown[]>> = {};
  const changed: string[] = [];
  const order = (id: string) => tests[id]?.order ?? 0;
  for (const { id, disabled } of workflow.nodes) {
    const pass = lastPass(run?.nodes ?? [], id);
    const outputs = tests[id]?.outputs ?? (pass?.outputSampleJson || (pass?.status === 'Skipped' && !disabled) ? samples(pass) : null);
    if (!outputs || onlyFiles(outputs)) continue;
    results[id] = Object.fromEntries(Object.entries(outputs).map(([port, sample]) => [port, sample.items]));
    const print = tests[id]?.print ?? ran?.[id];
    if (print !== now[id] || workflow.edges.some((e) => e.to === id && order(e.from) > order(id))) changed.push(id);
  }
  return { results, changed };
}

// Reef deletes the files of a run and of a test
function onlyFiles(outputs: Record<string, ItemsSample>): boolean {
  const all = Object.values(outputs);
  return all.some((o) => o.files.length) && !all.some((o) => o.items.length);
}

export function withTest(tests: Tests, prints: Prints, results: Record<string, Pick<StepTest, 'outputs' | 'warning'>>): Tests {
  const order = Math.max(0, ...Object.values(tests).map((t) => t.order)) + 1;
  return { ...tests, ...Object.fromEntries(Object.entries(results).map(([id, r]) => [id, { ...r, print: prints[id], order }])) };
}
