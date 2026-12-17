import { Activity, CalendarClock, Database, FileCode, LayoutGrid, MailCheck, Send, Workflow } from '@lucide/svelte';

export const overviewTabs = [
  { href: '/workflows', label: 'Workflows', icon: Workflow },
  { href: '/executions', label: 'Executions', icon: Activity },
  { href: '/connections', label: 'Connections', icon: Database },
  { href: '/destinations', label: 'Destinations', icon: Send },
  { href: '/templates', label: 'Templates', icon: FileCode },
];

const approvals = { href: '/approvals', label: 'Approvals', icon: MailCheck };

export const navItems = [
  { href: '/workflows', label: 'Overview', icon: LayoutGrid, paths: overviewTabs.map((t) => t.href) },
  { ...approvals, paths: [approvals.href] },
];

export const jobsItem = { href: '/jobs', label: 'Jobs', icon: CalendarClock, paths: ['/jobs'] };

export const goItems = [...overviewTabs, approvals, jobsItem];
