import { describe, expect, it } from 'vitest';
import { fromStored, maskSecrets, toStored } from '../src/lib/destinationSchema';

describe('fromStored', () => {
  it('matches select values to their option regardless of case', () => {
    const config = fromStored('Email', JSON.stringify({ EmailProvider: 'SMTP', SecurityMode: 'starttls' }));

    expect(config.EmailProvider).toBe('Smtp');
    expect(config.SecurityMode).toBe('StartTls');
  });

  it('reads the legacy SmtpHost key as the smtp host', () => {
    expect(fromStored('Email', JSON.stringify({ SmtpHost: 'mail.example.com' })).SmtpServer).toBe('mail.example.com');
  });
});

describe('maskSecrets', () => {
  it.each([
    ['Sftp', { Username: '[SECRET]', Password: '[SECRET]' }],
    ['Ftp', { Username: '[SECRET]', Password: '[SECRET]' }],
    ['Email', { SmtpUsername: '[SECRET]', SmtpPassword: '[SECRET]' }],
  ])('empties the stored credentials of %s and keeps them on save', (type, stored) => {
    const config = maskSecrets(type, fromStored(type, JSON.stringify(stored)));

    expect(Object.values(config)).not.toContain('[SECRET]');
    expect(JSON.parse(toStored(type, config))).toMatchObject(stored);
  });

  it('empties stored header values and keeps them on save', () => {
    const stored = { Headers: { 'X-Api-Key': '[SECRET]', 'X-Old': '[SECRET]' } };
    const config = maskSecrets('Http', fromStored('Http', JSON.stringify(stored)));
    expect(JSON.parse(String(config.Headers))).toEqual({ 'X-Api-Key': '', 'X-Old': '' });

    config.Headers = '{"X-Api-Key":"","X-Old":"new","X-Empty":""}';
    expect(JSON.parse(toStored('Http', config)).Headers).toEqual({ 'X-Api-Key': '[SECRET]', 'X-Old': 'new', 'X-Empty': '' });
  });
});
