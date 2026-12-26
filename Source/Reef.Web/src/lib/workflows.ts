import { api } from './api';
import { confirm } from './confirm.svelte';
import { notify } from './notify';
import { reconcileRecent } from './recent.svelte';
import { navigate } from './router.svelte';
import { runDuration } from './runDuration';
import { trackRun } from './runs.svelte';
import type { Workflow } from '../models/Workflow';
import type { WorkflowRevision } from '../models/WorkflowRevision';
import type { WorkflowExecution } from '../models/WorkflowExecution';

export async function listWorkflows(): Promise<Workflow[]> {
  const workflows = await api.get<Workflow[]>('/api/workflows');
  reconcileRecent(workflows);
  return workflows;
}

export const setWorkflowActive = (workflow: Workflow, active: boolean) =>
  api.put<WorkflowRevision>(`/api/workflows/${workflow.id}/active`, { active, version: workflow.version });

export function triggerHint(workflow: Workflow): string {
  const triggers = ['schedule', 'webhook', 'queue'].filter((type) => workflow.nodes.some((n) => n.type === type && !n.disabled));
  if (!triggers.length) return 'Add a schedule, webhook or queue trigger first. This changes nothing yet.';
  if (workflow.active) return `Runs on its ${triggers.join(' and ')}. Disable to stop it.`;
  const stopped = triggers.join(' and ').replace(/^./, (c) => c.toUpperCase());
  return `${stopped} ${triggers.length > 1 ? 'are' : 'is'} stopped. You can still run it by hand.`;
}

export function sendsEmail(workflow: Workflow): boolean {
  return workflow.nodes.some((n) => n.type === 'email' && n.config?.RequireApproval !== true);
}

// Email steps without approval ask first
export async function runWorkflow(workflow: Workflow, trigger?: string): Promise<WorkflowExecution | null> {
  if (
    sendsEmail(workflow) &&
    !(await confirm({
      title: `Send emails for ${workflow.name}?`,
      message: 'The workflow sends one email per row, or per group, to the recipients in the rows.',
      confirm: 'Send emails',
      danger: true,
    }))
  )
    return null;
  const key = `run-${workflow.id}`;
  notify.info(`${workflow.name} queued`, { key });
  const query = trigger ? `?trigger=${encodeURIComponent(trigger)}` : '';
  const run = await trackRun(workflow.id!, () => api.post<WorkflowExecution>(`/api/workflows/${workflow.id}/run${query}`));
  const editor = `/workflows/${workflow.id}`;
  if (run.status === 'Failed')
    notify.error(`${workflow.name}: ${run.errorMessage ?? 'Run failed'}`, {
      key,
      action: location.pathname === editor ? undefined : { label: 'Open', onClick: () => navigate(`${editor}?run=${run.id}`) },
    });
  else if (run.status === 'Waiting') {
    dispatchEvent(new Event('reef:approvals'));
    notify.info(`${workflow.name} waits for a decision in the Inbox`, {
      key,
      action: { label: 'Open inbox', onClick: () => navigate('/inbox') },
    });
  } else if (run.errorMessage) notify.warning(`${workflow.name} finished with a warning`, { key, description: run.errorMessage });
  else notify.success(`${workflow.name} ran completed in ${runDuration(run)}`, { key });
  return run;
}
