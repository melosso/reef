export interface LogEntry {
  line: number;
  fileName?: string | null;
  workflowId?: string | null;
  executionId?: string | null;
  eventName?: string | null;
  nodeId?: string | null;
  timestamp: string | null;
  level: string | null;
  severity: string | null;
  message: string;
  details: string | null;
}
