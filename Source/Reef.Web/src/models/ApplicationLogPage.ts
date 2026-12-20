import type { LogEntry } from './LogEntry';
import type { PagedResult } from './PagedResult';

export interface ApplicationLogPage extends PagedResult<LogEntry> {
  fileName: string | null;
  counts: Record<string, number>;
}
