import type { NodeTestResult } from './NodeTestResult';

export interface StepTest extends NodeTestResult {
  print: string;
  order: number;
}
