import { expect, it } from 'vitest';
import { formatCode } from '../src/lib/format';

it.each([
  ['StopRun', 'Stop run'],
  ['ApiKey', 'API key'],
  ['OidcSettings', 'OIDC settings'],
  ['MfaEnabled', 'MFA enabled'],
])('shows %s as %s', (code, label) => expect(formatCode(code)).toBe(label));
