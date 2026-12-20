import { runDuration } from './runDuration';
import { statusLabel } from './status';

const DONE: Record<string, string> = {
  Success: 'Succeeded',
  Failed: 'Failed',
  PartialSuccess: 'Partly succeeded',
  Warning: 'Finished with a warning',
};

// a run that went on past a failed step ends as Success with a message
export const shownStatus = (run: { status: string; errorMessage?: string | null; workflowId?: string }): string =>
  run.workflowId && run.status === 'Success' && run.errorMessage ? 'Warning' : run.status;

export function runOutcome(run: {
  status: string;
  startedAt: string;
  completedAt?: string | null;
  errorMessage?: string | null;
  workflowId?: string;
}): string {
  const status = shownStatus(run);
  const done = DONE[status];
  return done && run.completedAt ? `${done} in ${runDuration(run)}` : statusLabel(status);
}
