const KEY = 'reef.inspectorWidth';
const MIN = 360;
const CANVAS = 400;

export const loadInspectorWidth = (): number | null => Number(localStorage.getItem(KEY)) || null;

export function saveInspectorWidth(width: number | null): void {
  if (width === null) localStorage.removeItem(KEY);
  else localStorage.setItem(KEY, String(width));
}

export const fitInspector = (width: number, editor: number): number => Math.max(MIN, Math.min(width, editor - CANVAS));
