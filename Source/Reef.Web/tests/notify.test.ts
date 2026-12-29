import { toast } from 'svelte-sonner';
import { afterEach, expect, it, vi } from 'vitest';
import { ApiError } from '../src/lib/api';
import { copyText, notify } from '../src/lib/notify';

afterEach(() => vi.restoreAllMocks());

it('hides an error after 30 seconds unless it has an action', () => {
  vi.spyOn(console, 'error').mockImplementation(() => {});
  const error = vi.spyOn(toast, 'error');

  notify.error('Could not save');
  notify.error('Run failed', { action: { label: 'Open', onClick: () => {} } });

  expect(error.mock.calls.map(([, options]) => options?.duration)).toEqual([30000, Number.POSITIVE_INFINITY]);
});

it('logs a failure once without the response body', () => {
  const log = vi.spyOn(console, 'error').mockImplementation(() => {});
  const failure = new ApiError('Could not save', 500, [], { password: 'hunter2' });

  notify.fail(failure);

  expect(log.mock.calls).toEqual([['Could not save', failure.stack]]);
});

it('logs a warning with its description', () => {
  const log = vi.spyOn(console, 'warn').mockImplementation(() => {});

  notify.warning('Run finished with a warning', { description: 'One row was skipped' });

  expect(log.mock.calls).toEqual([['Run finished with a warning', 'One row was skipped']]);
});

it('copies without the clipboard API on plain HTTP', async () => {
  vi.stubGlobal('navigator', {});
  const setData = vi.fn();
  document.execCommand = () => {
    document.dispatchEvent(Object.assign(new Event('copy', { cancelable: true }), { clipboardData: { setData } }));
    return true;
  };
  const success = vi.spyOn(toast, 'success');
  await copyText('rf_new');
  vi.unstubAllGlobals();
  expect(setData).toHaveBeenCalledWith('text/plain', 'rf_new');
  expect(success).toHaveBeenCalled();
});
