import type { CatalogField, Config, FieldOption, Options } from './types';

export function getPath(obj: Config, path: string): unknown {
  return path
    .split('.')
    .reduce<unknown>((current, key) => (current && typeof current === 'object' ? (current as Config)[key] : undefined), obj);
}

export function setPath(obj: Config, path: string, value: unknown): void {
  const keys = path.split('.');
  let current = obj;
  for (const key of keys.slice(0, -1)) {
    if (!current[key] || typeof current[key] !== 'object' || Array.isArray(current[key])) current[key] = {};
    current = current[key] as Config;
  }
  const last = keys[keys.length - 1];
  if (value === undefined) delete current[last];
  else current[last] = value;
}

export function textOf(value: unknown): string {
  if (value === undefined || value === null) return '';
  if (typeof value === 'boolean') return value ? 'true' : 'false';
  return String(value);
}

export function suggestions(field: CatalogField, text: string, columns: string[]): FieldOption[] {
  if (field.format === 'column' || field.format === 'identifier') return columns.map((value) => ({ value, label: '' }));
  if (field.format === 'columns') {
    const head = /^.*,\s*/s.exec(text)?.[0] ?? '';
    const used = head.split(',').map((c) => c.trim());
    return columns.filter((c) => !used.includes(c)).map((c) => ({ value: head + c, label: '' }));
  }
  return field.kind === 'text' ? (field.options ?? []) : [];
}

export function listOf(value: unknown): string[] {
  if (Array.isArray(value)) return value.map(String);
  try {
    const parsed: unknown = JSON.parse(textOf(value) || '[]');
    return Array.isArray(parsed) ? parsed.map(String) : [];
  } catch {
    return [];
  }
}

export function visible(field: CatalogField, config: Config): boolean {
  if (field.hidden) return false;
  if (!field.showWhen) return true;
  const value = getPath(config, field.showWhen.key);
  if (!field.showWhen.values) return value !== undefined && value !== null && value !== '' && value !== false;
  return field.showWhen.values.some((v) => v.toLowerCase() === textOf(value).toLowerCase());
}

export function isSet(field: CatalogField, config: Config): boolean {
  const value = getPath(config, field.key);
  if (value === undefined || value === null || value === '' || value === false) return false;
  if (Array.isArray(value) && !value.length) return false;
  return field.default === undefined || field.default === null || textOf(value) !== textOf(field.default);
}

// Selects a saved secret of a known model provider in a new step
export function selectSecret(fields: CatalogField[], config: Config, options: Options): Config {
  const field = fields.find((f) => f.optionsSource === 'model-secrets');
  const secret = options['model-secrets']?.find((o) => o.forModels);
  if (field && secret) setPath(config, field.key, secret.value);
  return config;
}

export function defaultsFor(fields: CatalogField[]): Config {
  const config: Config = {};
  for (const field of fields) {
    if (field.default !== undefined && field.default !== null) setPath(config, field.key, structuredClone(field.default));
  }
  return config;
}
