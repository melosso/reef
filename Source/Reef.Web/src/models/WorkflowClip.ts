import type { WorkflowEdge } from './WorkflowEdge';
import type { WorkflowNode } from './WorkflowNode';
import type { WorkflowNote } from './WorkflowNote';

export interface WorkflowClip {
  name?: string;
  nodes: WorkflowNode[];
  edges: WorkflowEdge[];
  notes: WorkflowNote[];
}
