import { api } from './api';
import { confirm } from './confirm.svelte';
import type { WorkflowExecution } from '../models/WorkflowExecution';

const URL = '/api/workflow-executions/latest';
const SHORTEST_MS = 600;

export const runs = $state<{ latest: Record<string, WorkflowExecution>; started: string[] }>({ latest: {}, started: [] });

export const isRunning = (id: string): boolean => runs.started.includes(id) || runs.latest[id]?.status === 'Running';

export async function refreshRuns(): Promise<void> {
  const list = await api.get<WorkflowExecution[]>(URL);
  runs.latest = Object.fromEntries(list.map((r) => [r.workflowId, r]));
}

export async function stopRun(runId: string): Promise<void> {
  if (await confirm({ title: 'Stop this run?', message: 'Steps that finished are not undone.', confirm: 'Stop run', danger: true }))
    await api.post(`/api/workflow-executions/${runId}/stop`);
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
