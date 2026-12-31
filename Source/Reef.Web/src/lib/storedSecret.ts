// The api sends this text for a stored secret and keeps the secret when it comes back. No field shows it
export const STORED = '[SECRET]';
export const STORED_HINT = 'Stored. Type to replace it.';
export const STORED_VALUES_HINT = 'Stored values are empty. Type to replace them.';

type Values = Record<string, unknown>;
const isMap = (map: unknown): map is Values => !!map && typeof map === 'object' && !Array.isArray(map);
const swap = (map: Values, change: (name: string, value: unknown) => unknown) =>
  Object.fromEntries(Object.entries(map).map(([name, value]) => [name, change(name, value)]));

export const storedNames = (map: unknown): string[] => (isMap(map) ? Object.keys(map).filter((name) => map[name] === STORED) : []);

export const hideStored = (map: unknown): unknown => (isMap(map) ? swap(map, (_, value) => (value === STORED ? '' : value)) : map);

export const keepStored = (map: unknown, names: string[]): unknown =>
  isMap(map) ? swap(map, (name, value) => (value === '' && names.includes(name) ? STORED : value)) : map;
