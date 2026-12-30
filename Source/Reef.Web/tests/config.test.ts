import { describe, expect, it } from 'vitest';
import { isSet, selectSecret } from '../src/editor/config';
import type { CatalogField } from '../src/editor/types';

const field = (extra: Partial<CatalogField>): CatalogField => ({ key: 'Settings.headers', label: 'Headers', kind: 'text', ...extra });

describe('selectSecret', () => {
  const fields = [field({ key: 'SecretId', kind: 'select', optionsSource: 'model-secrets' })];
  it('selects the first secret of a known model provider', () => {
    const options = {
      'model-secrets': [
        { value: 'a', label: 'Shop' },
        { value: 'b', label: 'Models', forModels: true },
      ],
    };
    expect(selectSecret(fields, {}, options)).toEqual({ SecretId: 'b' });
    expect(selectSecret(fields, {}, { 'model-secrets': [{ value: 'a', label: 'Shop' }] })).toEqual({});
  });
});

describe('isSet', () => {
  it('is false for empty and default values', () => {
    expect(isSet(field({}), {})).toBe(false);
    expect(isSet(field({}), { Settings: { headers: '' } })).toBe(false);
    expect(isSet(field({ kind: 'bool' }), { Settings: { headers: false } })).toBe(false);
    expect(isSet(field({ default: 500 }), { Settings: { headers: 500 } })).toBe(false);
  });

  it('is true for a changed value', () => {
    expect(isSet(field({}), { Settings: { headers: '{"a":"b"}' } })).toBe(true);
    expect(isSet(field({ default: 500 }), { Settings: { headers: 100 } })).toBe(true);
  });
});
