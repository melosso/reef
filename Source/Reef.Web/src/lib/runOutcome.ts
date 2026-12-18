import { runDuration } from './runDuration';
import { statusLabel } from './status';

const DONE: Record<string, string> = { Success: 'Succeeded', Failed: 'Failed', PartialSuccess: 'Partly succeeded' };

export function runOutcome(run: { status: string; startedAt: string; completedAt?: string | null }): string {
  const done = DONE[run.status];
  return done && run.completedAt ? `${done} in ${runDuration(run)}` : statusLabel(run.status);
}
