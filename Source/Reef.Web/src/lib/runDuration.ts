import { formatDuration } from './format';

export const runDuration = (run: { startedAt: string; completedAt?: string | null }) =>
  run.completedAt ? formatDuration(Date.parse(run.completedAt) - Date.parse(run.startedAt)) : '';
