export interface InboxEntry {
  guid: string;
  kind: 'email' | 'step';
  title: string;
  from: string;
  at: string;
  status: string;
  attachments: boolean;
}
