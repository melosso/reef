export interface StepActivity {
  kind: 'rendered' | 'sent' | 'written' | 'affected' | 'failed';
  count: number;
  preview?: string | null;
  truncated?: boolean;
}
