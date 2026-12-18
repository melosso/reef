import type { ItemsSample } from './ItemsSample';
import type { WorkflowHold } from './WorkflowHold';

export interface WorkflowHoldPreview {
  hold: WorkflowHold;
  sample: ItemsSample | null;
}
