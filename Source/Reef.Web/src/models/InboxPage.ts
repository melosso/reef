import type { InboxEntry } from './InboxEntry';

export interface InboxPage {
  data: InboxEntry[];
  counts: Record<'pending' | 'approved' | 'history', number>;
  page: number;
  pageSize: number;
  totalPages: number;
}
