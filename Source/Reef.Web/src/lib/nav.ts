import { Activity, CalendarClock, Database, FileCode, KeyRound, LayoutGrid, Inbox, Send, Workflow } from '@lucide/svelte';

export const overviewTabs = [
  { href: '/workflows', label: 'Workflows', icon: Workflow },
  { href: '/executions', label: 'Executions', icon: Activity },
  { href: '/connections', label: 'Connections', icon: Database },
  { href: '/secrets', label: 'Secrets', icon: KeyRound },
  { href: '/destinations', label: 'Destinations', icon: Send },
  { href: '/templates', label: 'Templates', icon: FileCode },
];

const inbox = { href: '/inbox', label: 'Inbox', icon: Inbox };

export const navItems = [
  { href: '/workflows', label: 'Overview', icon: LayoutGrid, paths: overviewTabs.map((t) => t.href) },
  { ...inbox, paths: [inbox.href] },
];

export const jobsItem = { href: '/jobs', label: 'Jobs', icon: CalendarClock, paths: ['/jobs'] };

export const goItems = [...overviewTabs, inbox, jobsItem];
