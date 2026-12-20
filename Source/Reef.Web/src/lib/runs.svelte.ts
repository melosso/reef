import { api } from './api';
import type { WorkflowExecution } from '../models/WorkflowExecution';

const URL = '/api/workflow-executions/latest';
const SHORTEST_MS = 600;

export const runs = $state<{ latest: Record<string, WorkflowExecution>; started: string[] }>({ latest: {}, started: [] });

export const isRunning = (id: string): boolean => runs.started.includes(id) || runs.latest[id]?.status === 'Running';

export async function refreshRuns(): Promise<void> {
  const list = await api.get<WorkflowExecution[]>(URL);
  runs.latest = Object.fromEntries(list.map((r) => [r.workflowId, r]));
}

// the run endpoints answer when the run ends, a short run stays marked long enough to notice
export async function trackRun<T>(id: string, start: () => Promise<T>): Promise<T> {
  runs.started.push(id);
  const noticed = new Promise((resolve) => setTimeout(resolve, SHORTEST_MS));
  try {
    return await start();
  } finally {
    Promise.all([refreshRuns().catch(() => {}), noticed]).then(() => runs.started.splice(runs.started.indexOf(id), 1));
  }
}
