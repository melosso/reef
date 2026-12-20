import type { StepActivity } from './StepActivity';
import type { WorkflowFile } from './WorkflowFile';

export interface ItemsSample {
  columns: { name: string; type: string }[];
  items: Record<string, unknown>[];
  files: WorkflowFile[];
  total: number;
  nodeType?: string | null;
  activity?: StepActivity | null;
  splitColumn?: string | null;
  groups?: Record<string, ItemsSample> | null;
}
