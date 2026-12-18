import { api } from './api';
import { peek } from './responseCache';

const URLS = ['/api/email-approvals/count', '/api/workflow-holds/count'];

export const cachedInboxCount = () => URLS.reduce((n, url) => n + (peek<{ count: number }>(url)?.count ?? 0), 0);

export const inboxCount = () =>
  Promise.all(URLS.map((url) => api.get<{ count: number }>(url))).then((counts) => counts.reduce((n, r) => n + (r?.count ?? 0), 0));
