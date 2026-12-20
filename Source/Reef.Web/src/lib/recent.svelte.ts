import type { Workflow } from '../models/Workflow';

export interface RecentWorkflow {
  id: string;
  name: string;
  status?: 'ok' | 'err' | 'warn' | 'idle';
}

const KEY = 'reef_recent_workflows';

function load(): RecentWorkflow[] {
  try {
    return (JSON.parse(localStorage.getItem(KEY) ?? '[]') as RecentWorkflow[]).filter((r) => typeof r.id === 'string');
  } catch {
    return [];
  }
}

export const recent = $state({ items: load(), ready: false });

function store() {
  try {
    localStorage.setItem(KEY, JSON.stringify(recent.items));
  } catch {}
}

export function remember(item: RecentWorkflow): void {
  const known = recent.items.find((r) => r.id === item.id);
  recent.items = [{ ...known, ...item }, ...recent.items.filter((r) => r.id !== item.id)].slice(0, 5);
  store();
}

export function reconcileRecent(workflows: Workflow[]): void {
  const kept = recent.items.filter((item) => workflows.some((w) => w.id === item.id));
  if (kept.length !== recent.items.length) {
    recent.items = kept;
    store();
  }
  recent.ready = true;
}

export function forget(id: string): void {
  recent.items = recent.items.filter((r) => r.id !== id);
  store();
}
