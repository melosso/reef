import { expect, it } from 'vitest';
import { ignorePasswordManagers } from '../src/lib/passwordManagers';

const ignored = (id: string) => document.getElementById(id)!.hasAttribute('data-1p-ignore');

it('marks present and added fields until it stops', async () => {
  document.body.innerHTML = '<input id="present">';
  const stop = ignorePasswordManagers();
  document.body.insertAdjacentHTML('beforeend', '<div><form id="form"><input id="nested" type="password"></form></div><textarea id="added"></textarea>');
  await Promise.resolve();
  expect(['present', 'form', 'nested', 'added'].map(ignored)).toEqual([true, true, true, true]);

  stop();
  document.body.insertAdjacentHTML('beforeend', '<input id="login">');
  await Promise.resolve();
  expect(ignored('login')).toBe(false);
});
