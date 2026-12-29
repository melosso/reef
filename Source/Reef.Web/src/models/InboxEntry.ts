export interface InboxEntry {
  guid: string;
  kind: 'email' | 'step';
  title: string;
  from: string;
  recipients: string | null;
  at: string;
  status: string;
  attachments: boolean;
}
