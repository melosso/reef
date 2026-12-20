export interface AuditEntry {
  id: string;
  timestamp: string;
  entityType: string;
  entityId: string | null;
  entityCode: string | null;
  entityName: string | null;
  action: string;
  performedBy: string;
  ipAddress: string | null;
  changes: string | null;
}
