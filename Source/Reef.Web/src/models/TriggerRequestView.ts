export interface TriggerRequestView {
  receivedAt: string;
  contentType?: string | null;
  size: number;
  headers: Record<string, string>;
  query: Record<string, string>;
  format: 'Empty' | 'Json' | 'Text' | 'Binary' | 'Hidden';
  text?: string | null;
  truncated: boolean;
  hasHidden: boolean;
  attempts: number;
}
