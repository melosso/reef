import type { FieldError } from '../lib/api';

export interface SetupStep {
  id: string;
  name: string;
  icon: string;
  issues: FieldError[];
}
