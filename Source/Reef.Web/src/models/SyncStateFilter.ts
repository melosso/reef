export interface SyncStateFilter {
  scope: 'all' | 'ids' | 'dates';
  ids?: string[];
  from?: string | null;
  to?: string | null;
}
