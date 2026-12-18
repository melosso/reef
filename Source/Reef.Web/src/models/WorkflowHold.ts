import type { ApprovalRequest } from './ApprovalRequest';

export interface WorkflowHold {
  guid: string;
  workflowExecutionId: string;
  workflowId: string;
  workflowName?: string | null;
  nodeId: string;
  stepName: string;
  rowCount: number;
  request: ApprovalRequest;
  status: string;
  createdAt: string;
  decidedBy?: string | null;
  decidedAt?: string | null;
}
