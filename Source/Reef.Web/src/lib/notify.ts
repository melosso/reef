import { toast } from 'svelte-sonner';
import { ApiError } from './api';

interface Options {
  key?: string;
  description?: string;
  action?: { label: string; onClick: () => void };
  stack?: string;
}

const details = (message: string, o: Options) => [message, o.description, o.stack].filter((part) => part !== undefined);

export const notify = {
  success: (message: string, o: Options = {}) => toast.success(message, { id: o.key, description: o.description, duration: 4000 }),
  info: (message: string, o: Options = {}) =>
    toast.info(message, { id: o.key, description: o.description, action: o.action, duration: 5000 }),
  warning: (message: string, o: Options = {}) => {
    console.warn(...details(message, o));
    return toast.warning(message, { id: o.key, description: o.description, duration: 8000 });
  },
  error: (message: string, o: Options = {}) => {
    console.error(...details(message, o));
    return toast.error(message, {
      id: o.key,
      description: o.description,
      action: o.action,
      duration: o.action ? Number.POSITIVE_INFINITY : 30000,
    });
  },
  fail: (error: unknown, key?: string) => {
    if (error instanceof ApiError && error.status === 0) return;
    // The password dialog is open
    if (error instanceof ApiError && (error.body as { passwordChangeRequired?: boolean } | null)?.passwordChangeRequired) return;
    const message = error instanceof Error ? error.message : String(error);
    const extra =
      error instanceof ApiError && error.errors.length > 1
        ? `${error.errors.length - 1} more ${error.errors.length === 2 ? 'problem' : 'problems'} in this form`
        : undefined;
    return notify.error(message, { key, description: extra, stack: error instanceof Error ? error.stack : undefined });
  },
};

function copyByCommand(text: string): boolean {
  const fill = (event: ClipboardEvent) => {
    event.preventDefault();
    event.stopImmediatePropagation();
    event.clipboardData?.setData('text/plain', text);
  };
  document.addEventListener('copy', fill, { capture: true, once: true });
  const copied = document.execCommand('copy');
  document.removeEventListener('copy', fill, { capture: true });
  return copied;
}

export async function copyText(text: string): Promise<void> {
  try {
    // Browsers offer the clipboard API on HTTPS and localhost only
    if (navigator.clipboard) await navigator.clipboard.writeText(text);
    else if (!copyByCommand(text)) throw new Error('Copy refused');
    toast.success('Copied to clipboard', { id: 'copied', duration: 1500 });
  } catch {
    toast.error('Copy failed. Clipboard access is blocked.', { id: 'copied', duration: 3000 });
  }
}

document.addEventListener('click', (e) => {
  const target = e.target as Element;
  if (target.closest('button')) return;
  const item = target.closest('[data-sonner-toast]');
  if (!item || item.getAttribute('data-id') === 'copied') return;
  const text = [item.querySelector('[data-title]')?.textContent, item.querySelector('[data-description]')?.textContent]
    .filter(Boolean)
    .join('\n');
  if (text) copyText(text);
});
