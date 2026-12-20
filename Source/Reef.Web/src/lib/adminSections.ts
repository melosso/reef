import {
  Bell,
  Cable,
  BookOpen,
  CalendarClock,
  History,
  KeyRound,
  Mail,
  ScrollText,
  Server,
  ShieldCheck,
  Terminal,
  TriangleAlert,
  Users,
} from '@lucide/svelte';

export const adminSections = [
  {
    title: 'Monitoring',
    tabs: [
      { id: 'system', icon: Server, label: 'System' },
      { id: 'logs', icon: ScrollText, label: 'Logs' },
      { id: 'audit', icon: History, label: 'Audit log' },
    ],
  },
  {
    title: 'Access',
    tabs: [
      { id: 'users', icon: Users, label: 'Users' },
      { id: 'api-keys', icon: KeyRound, label: 'API keys' },
      { id: 'oidc', icon: ShieldCheck, label: 'OIDC' },
    ],
  },
  {
    title: 'Integration',
    tabs: [
      { id: 'mcp', icon: Cable, label: 'MCP' },
      { id: 'context', icon: BookOpen, label: 'Context' },
    ],
  },
  {
    title: 'Configuration',
    tabs: [
      { id: 'notifications', icon: Bell, label: 'Notifications' },
      { id: 'email-templates', icon: Mail, label: 'Email templates' },
      { id: 'interpreters', icon: Terminal, label: 'Interpreters' },
    ],
  },
  {
    title: 'Maintenance',
    tabs: [
      { id: 'jobs', icon: CalendarClock, label: 'Jobs' },
      { id: 'danger', icon: TriangleAlert, label: 'Danger zone' },
    ],
  },
];

export const adminHref = (id: string) => (id === 'system' ? '/admin' : id === 'jobs' ? '/jobs' : `/admin/${id}`);
