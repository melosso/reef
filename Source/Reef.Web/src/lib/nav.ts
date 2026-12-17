import { Activity, CalendarClock, Database, FileCode, LayoutDashboard, LayoutGrid, MailCheck, Send, Workflow } from '@lucide/svelte';

export const overviewTabs = [
  { href: '/workflows', label: 'Workflows', icon: Workflow },
  { href: '/connections', label: 'Connections', icon: Database },
  { href: '/destinations', label: 'Destinations', icon: Send },
  { href: '/templates', label: 'Templates', icon: FileCode },
];

const jobs = { href: '/jobs', label: 'Jobs', icon: CalendarClock };
const executions = { href: '/executions', label: 'Executions', icon: Activity };
const approvals = { href: '/approvals', label: 'Approvals', icon: MailCheck };

export const navItems = [
  { href: '/workflows', label: 'Overview', icon: LayoutGrid, paths: overviewTabs.map((t) => t.href) },
  { ...jobs, paths: [jobs.href] },
  { ...executions, paths: [executions.href] },
  { ...approvals, paths: [approvals.href] },
];

export const goItems = [{ href: '/dashboard', label: 'Dashboard', icon: LayoutDashboard }, ...overviewTabs, jobs, executions, approvals];
