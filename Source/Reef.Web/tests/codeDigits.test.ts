import { describe, expect, it } from 'vitest';
import { placeDigits } from '../src/lib/codeDigits';

const empty = () => Array<string>(6).fill('');

describe('placeDigits', () => {
  it('spreads a pasted code over the boxes from the current one', () => {
    const result = placeDigits(empty(), 0, '482 913');
    expect(result.digits.join('')).toBe('482913');
    expect(result.focus).toBe(5);
  });

  it('keeps one digit per box and moves to the next', () => {
    const result = placeDigits(empty(), 2, '7');
    expect(result.digits).toEqual(['', '', '7', '', '', '']);
    expect(result.focus).toBe(3);
  });

  it('clears the box when the input holds no digit', () => {
    const result = placeDigits(['1', '2', '', '', '', ''], 1, 'x');
    expect(result.digits).toEqual(['1', '', '', '', '', '']);
    expect(result.focus).toBe(1);
  });
});
