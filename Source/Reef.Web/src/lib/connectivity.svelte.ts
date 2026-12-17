export type ConnectionState = 'online' | 'offline' | 'restored';

export const connection = $state<{ state: ConnectionState }>({ state: 'online' });

const PROBE_MS = 5000;
const RESTORED_MS = 2000;
let probe: ReturnType<typeof setInterval> | null = null;
let settle: ReturnType<typeof setTimeout> | null = null;

export function markOffline(): void {
  if (probe) return;
  if (settle) clearTimeout(settle);
  connection.state = 'offline';
  probe = setInterval(checkNow, PROBE_MS);
}

export function markOnline(): void {
  if (!probe) return;
  clearInterval(probe);
  probe = null;
  connection.state = 'restored';
  settle = setTimeout(() => (connection.state = 'online'), RESTORED_MS);
}

export async function checkNow(): Promise<void> {
  const response = await fetch('/health', { cache: 'no-store' }).catch(() => null);
  if (response?.ok) markOnline();
}
