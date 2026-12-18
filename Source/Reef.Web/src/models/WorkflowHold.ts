export interface WorkflowHold {
  guid: string;
  workflowExecutionId: string;
  workflowId: string;
  workflowName?: string | null;
  nodeId: string;
  stepName: string;
  rowCount: number;
  status: string;
  createdAt: string;
  decidedBy?: string | null;
  decidedAt?: string | null;
}
