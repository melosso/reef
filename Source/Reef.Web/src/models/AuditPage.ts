import type { AuditEntry } from './AuditEntry';
import type { PagedResult } from './PagedResult';

export interface AuditPage extends PagedResult<AuditEntry> {
  entityTypes: string[];
  actions: string[];
}
