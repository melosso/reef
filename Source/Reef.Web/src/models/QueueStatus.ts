export interface QueueStatus {
  state: 'Off' | 'Connecting' | 'Listening' | 'Retrying';
  error?: string | null;
  waiting: number;
  failed: number;
}
