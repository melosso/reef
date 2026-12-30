import { api } from '../lib/api';
import type { OptionRecord } from '../models/OptionRecord';
import { usesMessages, usesRecords } from '../models/Connection';
import { hostName } from '../models/Secret';
import type { FieldOption, Options } from './types';

const SOURCES: Record<
  string,
  { url: string; filter?: (x: OptionRecord) => boolean; map: (x: OptionRecord) => { value: string; label: string } }
> = {
  connections: {
    url: '/api/connections',
    filter: (c) => !usesMessages(c.type),
    map: (c) => ({ value: c.id, label: usesRecords(c.type) ? `${c.name} (${c.type})` : c.name, recordApi: usesRecords(c.type) }),
  },
  queues: { url: '/api/connections', filter: (c) => usesMessages(c.type), map: (c) => ({ value: c.id, label: `${c.name} (${c.type})` }) },
  destinations: {
    url: '/api/destinations',
    filter: (d) => d.type !== 'Email',
    map: (d) => ({ value: d.id, label: `${d.name} (${d.type})` }),
  },
  'email-destinations': { url: '/api/destinations', filter: (d) => d.type === 'Email', map: (d) => ({ value: d.id, label: d.name }) },
  secrets: {
    url: '/api/secrets',
    filter: (s) => !['ConnectionPassword', 'SshPassword', 'SshKey'].includes(s.type ?? ''),
    map: (s) => ({ value: s.id, label: `${s.name} (${hostName(s.host ?? '')})` }),
  },
  'model-secrets': {
    url: '/api/secrets',
    filter: (s) => s.type === 'Bearer' || s.type === 'ApiKey',
    map: (s) => ({ value: s.id, label: `${s.name} (${hostName(s.host ?? '')})`, forModels: s.forModels }),
  },
  'ssh-secrets': {
    url: '/api/secrets',
    filter: (s) => s.type === 'SshPassword' || s.type === 'SshKey',
    map: (s) => ({ value: s.id, label: `${s.name} (${s.host ?? ''})` }),
  },
  templates: { url: '/api/templates', map: (t) => ({ value: t.id, label: t.outputFormat ? `${t.name} (${t.outputFormat})` : t.name }) },
};

export function addModelSecret(options: Options, secret: OptionRecord): void {
  options['model-secrets'] = [...(options['model-secrets'] ?? []), SOURCES['model-secrets'].map(secret)];
}

export const loadModels = (secretId: string, format: string, path: string): Promise<FieldOption[]> =>
  api
    .get<string[]>(`/api/secrets/${secretId}/models?${new URLSearchParams({ format, path })}`)
    .then((names) => names.map((value) => ({ value, label: '' })))
    .catch(() => []);

export async function loadOptions(): Promise<Options> {
  const urls = [...new Set(Object.values(SOURCES).map((s) => s.url))];
  const results = await Promise.all(urls.map((url) => api.get<OptionRecord[]>(url).catch(() => [])));
  const byUrl = Object.fromEntries(urls.map((url, i) => [url, Array.isArray(results[i]) ? results[i] : []]));
  const options: Options = Object.fromEntries(
    Object.entries(SOURCES).map(([name, source]) => [name, byUrl[source.url].filter(source.filter ?? (() => true)).map(source.map)]),
  );
  const targets = byUrl['/api/destinations'].filter((d) => d.type !== 'Email');
  const endpoints = await Promise.all(targets.map((d) => api.get<OptionRecord[]>(`/api/destinations/${d.id}/endpoints`).catch(() => [])));
  options['destination-endpoints'] = targets.flatMap((d, i) =>
    (endpoints[i] ?? []).map((e) => ({ value: e.id, label: `${d.name}: ${e.name}` })),
  );
  return options;
}
