import type { Workflow } from '../models/Workflow';
import type { WorkflowExecution } from '../models/WorkflowExecution';

const statuses = new Set(['Running', 'Success', 'Warning', 'Failed', 'Skipped', 'Waiting']);

function failure(message: string | null | undefined) {
  if (!message) return undefined;
  if (/SQLite Error 19: ['"]?CHECK constraint failed/i.test(message)) return 'SQLite CHECK constraint failed';
  if (/SQLite Error 19:/i.test(message)) return 'SQLite constraint violation';
  if (/SQLite Error 1: ['"]?incomplete input/i.test(message)) return 'Incomplete SQLite statement';
  if (/SQLite Error 1:/i.test(message)) return 'SQLite statement error';
  if (/timed? out|timeout/i.test(message)) return 'Timeout';
  if (/unauthorized|authentication failed/i.test(message)) return 'Authentication failed';
  if (/permission denied|access denied|forbidden/i.test(message)) return 'Access denied';
  return 'Details withheld';
}

function outcome(item: Pick<WorkflowExecution, 'status' | 'startedAt' | 'completedAt' | 'errorMessage'>) {
  return {
    status: statuses.has(item.status) ? item.status : 'Unknown',
    durationMs: item.completedAt ? Date.parse(item.completedAt) - Date.parse(item.startedAt) : null,
    error: failure(item.errorMessage),
  };
}

function aliases() {
  const ids = new Map<string, number>();
  return (key: string) => {
    if (!ids.has(key)) ids.set(key, ids.size + 1);
    return ids.get(key);
  };
}

export function executionReport(workflow: Workflow, run: WorkflowExecution, dirty: boolean, catalogTypes: string[]): string {
  const node = aliases();
  const port = aliases();
  const matches = !dirty && workflow.id === run.workflowId && workflow.version === run.workflowVersion;
  const graph = matches
    ? {
        nodes: workflow.nodes.map((n) => ({
          id: node(n.id),
          type: catalogTypes.includes(n.type) ? n.type : 'unknown',
          disabled: !!n.disabled,
        })),
        edges: workflow.edges.map((edge) => ({
          from: node(edge.from),
          fromPort: port(edge.fromPort),
          to: node(edge.to),
          toPort: port(edge.toPort),
        })),
      }
    : null;

  return JSON.stringify(
    {
      workflowId: run.workflowId,
      executionId: run.id,
      workflowVersion: Number(run.workflowVersion),
      graph,
      graphOmitted: matches ? undefined : 'Editor differs from the executed version',
      trigger: node(run.triggerNodeId),
      ...outcome(run),
      steps: run.nodes.map((step) => ({
        node: node(step.nodeId),
        iteration: Number(step.iteration),
        rows: Number(step.rowCount),
        ...outcome(step),
      })),
    },
    null,
    2,
  );
}
