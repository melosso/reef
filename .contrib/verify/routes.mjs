import { server } from './browser.mjs';

const { ids } = server;
export const ADMIN_TABS = ['system', 'logs', 'audit', 'users', 'api-keys', 'oidc', 'mcp', 'context', 'notifications', 'email-templates', 'interpreters', 'danger'];
export const ROUTES = {
  '/workflows': '/workflows',
  '/workflows/new': '/workflows/new',
  '/workflows/:id': `/workflows/${ids.good}`,
  '/workflows/:id failing': `/workflows/${ids.failing}`,
  '/workflows/:id webhook': `/workflows/${ids.hook}`,
  '/workflows/:id 30 steps': `/workflows/${ids.large}`,
  '/connections': '/connections',
  '/connections/new': '/connections/new',
  '/connections/:id': `/connections/${ids.connection}`,
  '/secrets': '/secrets',
  '/secrets/new': '/secrets/new',
  '/secrets/:id': `/secrets/${ids.secret}`,
  '/destinations': '/destinations',
  '/destinations/new': '/destinations/new',
  '/destinations/:id': `/destinations/${ids.destination}`,
  '/templates': '/templates',
  '/templates/new': '/templates/new',
  '/templates/:id': `/templates/${ids.template}`,
  '/jobs': '/jobs',
  '/executions': '/executions',
  '/executions/:id': `/executions/${ids.execution}`,
  '/inbox': '/inbox',
  '/inbox/history': '/inbox/history',
  '/admin': '/admin',
  ...Object.fromEntries(ADMIN_TABS.slice(1).map((t) => [`/admin/${t}`, `/admin/${t}`])),
  '/account': '/account',
  '/account/security': '/account/security',
  '/nope (not found)': '/nope',
};
// Old addresses and where they end
export const REDIRECTS = {
  '/dashboard': '/workflows',
  '/profiles/5': '/workflows',
  '/email-approvals?tab=history': '/inbox/history',
  '/approvals': '/inbox',
  '/admin?tab=apikeys': '/admin/api-keys',
  '/account?tab=mfa': '/account/security',
  [`/connections?id=${ids.connection}`]: `/connections/${ids.connection}`,
  '/executions/?status=Failed': '/executions?status=Failed',
};
