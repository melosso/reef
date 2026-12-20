import type { WorkflowRevision } from './WorkflowRevision';

export interface WebhookToken extends WorkflowRevision {
  url: string;
  token: string;
}
