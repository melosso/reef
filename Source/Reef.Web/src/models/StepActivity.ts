export interface StepActivity {
  kind: 'rendered' | 'sent' | 'written' | 'affected';
  count: number;
  preview?: string | null;
  truncated?: boolean;
}
