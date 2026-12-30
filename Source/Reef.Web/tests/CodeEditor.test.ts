import { render, screen } from '@testing-library/svelte';
import { expect, it } from 'vitest';
import CodeEditor from '../src/editor/CodeEditor.svelte';

it('highlights HTML tags and attribute values', () => {
  render(CodeEditor, { id: 'body', label: 'HTML body', language: 'html', value: '<p class="note">Hello</p>', onchange: () => {} });
  const colored = [...screen.getByLabelText('HTML body').querySelectorAll('span[class]')].map((s) => s.textContent);
  expect(colored).toEqual(expect.arrayContaining(['p', 'class', '"note"']));
  expect(colored).not.toContain('Hello');
});
