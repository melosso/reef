export interface Secret {
  id: string;
  name: string;
  type: string;
  value: string;
  host: string;
  keyName?: string | null;
  createdAt: string;
  updatedAt: string;
}

export const hostName = (host: string) => host.replace(/^https:\/\//, '');
