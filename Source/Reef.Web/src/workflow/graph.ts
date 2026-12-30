import type { StatusKind } from '../components/StatusMark.svelte';
import { textOf } from '../editor/config';
import type { ItemsSample } from '../models/ItemsSample';
import type { NodeRun } from '../models/NodeRun';
import type { Workflow } from '../models/Workflow';
import type { WorkflowEdge } from '../models/WorkflowEdge';
import type { WorkflowNodeDefinition } from '../models/WorkflowNodeDefinition';

export const PALETTE_ID = 'workflow-steps';

const COLUMN = 300;
const ROW = 160;
const PER_ROW = 8;

// Keeps the buttons of several outputs apart
export const portsHeight = (outputs: number) => (outputs > 1 ? (outputs + 1) * (outputs < 4 ? 26 : 20) : 0);

// Ranks steps by longest path and wraps every eight ranks
export function tidy(workflow: Workflow, height: (node: Workflow['nodes'][number]) => number = () => 0): void {
  const next = new Map<string, string[]>();
  for (const e of workflow.edges) next.set(e.from, [...(next.get(e.from) ?? []), e.to]);
  const incoming = new Set(workflow.edges.map((e) => e.to));
  const rank = new Map<string, number>();
  const path = new Set<string>();
  const visit = (id: string, r: number) => {
    if (path.has(id) || (rank.get(id) ?? -1) >= r) return;
    rank.set(id, r);
    path.add(id);
    for (const to of next.get(id) ?? []) visit(to, r + 1);
    path.delete(id);
  };
  workflow.nodes.filter((n) => !incoming.has(n.id)).forEach((n) => visit(n.id, 0));
  workflow.nodes.forEach((n) => rank.has(n.id) || visit(n.id, 0));
  const columns = new Map<number, typeof workflow.nodes>();
  for (const n of workflow.nodes) columns.set(rank.get(n.id)!, [...(columns.get(rank.get(n.id)!) ?? []), n]);
  const last = Math.max(0, ...rank.values());
  let top = 0;
  for (let row = 0; row * PER_ROW <= last; row++) {
    let bottom = top + ROW;
    for (let col = 0; col < PER_ROW; col++) {
      const column = columns.get(row * PER_ROW + col) ?? [];
      let y = top;
      for (const n of column) {
        n.x = col * COLUMN;
        n.y = y;
        y += Math.max(ROW, height(n) + 40);
      }
      bottom = Math.max(bottom, y);
    }
    top = bottom + 80;
  }
}

// Unnamed steps of one type get a number
export function stepTitle(workflow: Workflow, node: Workflow['nodes'][number], label: string): string {
  if (node.name) return node.name;
  const same = workflow.nodes.filter((n) => n.type === node.type && !n.name);
  return same.length > 1 ? `${label} ${same.indexOf(node) + 1}` : label;
}

export const GROUPS = ['Triggers', 'Sources', 'Transform', 'Flow', 'Deliver', 'Hooks'];

// The first output is called success once a step has an error output
export const portLabel = (port: string): string => (port === 'main' ? 'success' : port);

export function outputsOf(def: WorkflowNodeDefinition, config: Record<string, unknown>): string[] {
  const ports = def.type === 'switch' ? switchOutputs(config) : def.outputs;
  return def.fields.some((f) => f.key === 'OnError') && config.OnError === 'ErrorOutput' ? [...ports, 'error'] : ports;
}

export const isTool = (workflow: Workflow, id: string): boolean =>
  workflow.edges.some((e) => e.to === id && e.fromPort === 'tools' && workflow.nodes.find((n) => n.id === e.from)?.type === 'agent');

function switchOutputs(config: Record<string, unknown>): string[] {
  const cases = Array.isArray(config.Cases) ? (config.Cases as Record<string, unknown>[]) : [];
  const values = cases.map((c) => textOf(c.Value)).filter((v) => v.length > 0);
  return [...new Set(values), 'fallback'];
}

// Target endpoint for a toolbar step, or null if multiple ends remain open.
export function openEnd(
  workflow: Workflow,
  definition: (type: string) => WorkflowNodeDefinition | undefined,
  selected: string | null,
): { node: string; port: string } | null {
  const ends = workflow.nodes.flatMap((n) => {
    const def = definition(n.type);
    const ports =
      def && !isTool(workflow, n.id) ? outputsOf(def, n.config).filter((p) => p !== 'error' && !(n.type === 'agent' && p === 'tools')) : [];
    return ports
      .filter((port) => !workflow.edges.some((e) => e.from === n.id && e.fromPort === port))
      .map((port) => ({ node: n.id, port }));
  });
  return ends.find((e) => e.node === selected) ?? (ends.length === 1 ? ends[0] : null);
}

export function nextId(type: string, workflow: Workflow): string {
  const taken = new Set(workflow.nodes.map((n) => n.id));
  for (let i = 1; ; i++) if (!taken.has(`${type}${i}`)) return `${type}${i}`;
}

export function samples(run: NodeRun | undefined, side: 'input' | 'output' = 'output'): Record<string, ItemsSample> {
  const json = side === 'input' ? run?.inputSampleJson : run?.outputSampleJson;
  if (!json) return {};
  try {
    return JSON.parse(json) as Record<string, ItemsSample>;
  } catch {
    return {};
  }
}

// a step that compares rows shows how many of them it passed on
export function rowsLabel(run: NodeRun): string {
  const groups = run.outputSampleJson?.includes('"groups":{') ? Object.entries(samples(run).main?.groups ?? {}) : [];
  const total = groups.reduce((sum, [name, g]) => sum + (name === 'not matched' ? 0 : g.total), 0);
  return `${run.rowCount}${groups.length ? ` of ${total}` : ''} ${(groups.length ? total : run.rowCount) === 1 ? 'row' : 'rows'}`;
}

export const stepKind = (status: string): StatusKind =>
  status === 'Failed'
    ? 'err'
    : status === 'Warning' || status === 'Waiting'
      ? 'warn'
      : status === 'Skipped'
        ? 'off'
        : status === 'Running'
          ? 'run'
          : 'ok';

export function lastPass(runs: NodeRun[], nodeId: string): NodeRun | undefined {
  return runs.filter((r) => r.nodeId === nodeId).at(-1);
}

export function carriedRows(runs: NodeRun[], edge: WorkflowEdge, fromTrigger: boolean): boolean {
  const source = lastPass(runs, edge.from);
  return !!source && (fromTrigger || !!samples(source)[edge.fromPort]?.total);
}

const LAP_STAGGER_MS = 80;
const LAP_STAGGER_MAX = 5;
// the last lap starts after the full stagger and takes 480 ms
export const LAPS_MS = LAP_STAGGER_MAX * LAP_STAGGER_MS + 600;

// steps that ended between two polls, with the delay that replays them in run order
export function arrivals(before: NodeRun[], after: NodeRun[]): Record<string, number> {
  const seen = new Set(before.map((r) => r.nodeId));
  const ids = new Set(after.filter((r) => !seen.has(r.nodeId) && r.status !== 'Running' && r.status !== 'Skipped').map((r) => r.nodeId));
  return Object.fromEntries([...ids].map((id, i) => [id, Math.min(i, LAP_STAGGER_MAX) * LAP_STAGGER_MS]));
}

// Snapshot before change same keys merge
export class History {
  #past: string[] = [];
  #future: string[] = [];
  #key: string | null = null;

  record(before: string, key: string | null = null) {
    if (key && key === this.#key) return;
    this.#key = key;
    this.#past.push(before);
    if (this.#past.length > 100) this.#past.shift();
    this.#future = [];
  }

  undo(current: string): string | null {
    const previous = this.#past.pop();
    if (previous === undefined) return null;
    this.#future.push(current);
    this.#key = null;
    return previous;
  }

  redo(current: string): string | null {
    const next = this.#future.pop();
    if (next === undefined) return null;
    this.#past.push(current);
    this.#key = null;
    return next;
  }

  get canUndo() {
    return this.#past.length > 0;
  }

  get canRedo() {
    return this.#future.length > 0;
  }
}
