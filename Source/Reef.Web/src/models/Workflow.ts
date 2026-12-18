import type { WorkflowEdge } from './WorkflowEdge';
import type { WorkflowNode } from './WorkflowNode';
import type { WorkflowNote } from './WorkflowNote';

export interface Workflow {
  id?: string | null;
  name: string;
  version?: number;
  active: boolean;
  maxPasses: number;
  nodes: WorkflowNode[];
  edges: WorkflowEdge[];
  notes?: WorkflowNote[];
  updatedAt?: string | null;
}
