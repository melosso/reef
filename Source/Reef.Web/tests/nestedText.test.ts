import { describe, expect, it } from 'vitest';
import { nestedText } from '../src/lib/nestedText';

describe('nestedText', () => {
  it('indents objects and arrays as key value lines', () => {
    expect(nestedText({ url: 'https://x', labels: [{ name: 'bug' }], draft: false })).toBe(
      'url: https://x\nlabels\n  0\n    name: bug\ndraft: false',
    );
  });

  it('cuts long values after 30 lines', () => {
    const lines = nestedText(Array.from({ length: 50 }, (_, i) => i)).split('\n');
    expect(lines).toHaveLength(31);
    expect(lines.at(-1)).toBe('…');
  });
});
