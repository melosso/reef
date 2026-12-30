export function isSimple(value: unknown): boolean {
  return typeof value !== 'object' || value === null || !Object.keys(value).length;
}

export function isEmpty(value: unknown): boolean {
  return value === '' || (typeof value === 'object' && isSimple(value));
}

// Missing columns stay blank
export function valueText(value: unknown): string {
  if (value === undefined) return '';
  if (value === '') return 'empty';
  if (Array.isArray(value)) return '[empty array]';
  return typeof value === 'object' && value ? '{empty object}' : String(value);
}
