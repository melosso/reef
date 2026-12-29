import { forget } from './responseCache';
import type { SessionData } from '../models/SessionData';

try {
  for (const key of ['reef_token', 'reef_username', 'reef_role', 'reef_display_name']) localStorage.removeItem(key);
} catch {}

// Tells the login page that a cookie may exist, so a new visitor sends no refused request
const MARK = 'reef_session';

export function maySignIn(): boolean {
  try {
    return localStorage.getItem(MARK) !== null;
  } catch {
    return true;
  }
}

function mark(on: boolean): void {
  try {
    if (on) localStorage.setItem(MARK, '1');
    else localStorage.removeItem(MARK);
  } catch {}
}

let revision = 0;
export const session = $state({
  token: null as string | null,
  username: '',
  role: '',
  displayName: null as string | null,
});

export function token(): string | null {
  return session.token;
}

export function isAdmin(): boolean {
  return session.role.toLowerCase() === 'admin';
}

export function displayName(): string {
  return session.displayName || session.username || 'User';
}

export function storeSession(data: SessionData): void {
  session.token = data.token;
  session.username = data.username;
  session.role = data.role;
  session.displayName = data.displayName ?? null;
  mark(true);
  revision++;
}

export function clearSession(): void {
  forget();
  session.token = null;
  session.username = '';
  session.role = '';
  session.displayName = null;
  mark(false);
  revision++;
}

export async function restoreFromCookie(): Promise<boolean> {
  const started = revision;
  const response = await fetch('/api/auth/refresh', { method: 'POST', credentials: 'same-origin' }).catch(() => null);
  if (!response?.ok) return false;
  const data: SessionData | null = await response.json().catch(() => null);
  if (!data?.token || revision !== started) return false;
  storeSession(data);
  return true;
}

export async function refresh(): Promise<void> {
  const current = session.token;
  if (!current) return;
  const response = await fetch('/api/auth/refresh', { method: 'POST', headers: { Authorization: `Bearer ${current}` } }).catch(
    () => null,
  );
  if (response?.status === 401 && current === session.token) clearSession();
  if (!response?.ok) return;
  const data: SessionData | null = await response.json().catch(() => null);
  if (data?.token && current === session.token) storeSession(data);
}
