export function placeDigits(digits: string[], index: number, text: string): { digits: string[]; focus: number } {
  const incoming = text.replace(/\D/g, '');
  const next = [...digits];
  if (!incoming) {
    next[index] = '';
    return { digits: next, focus: index };
  }
  let i = index;
  for (const digit of incoming) {
    if (i >= next.length) break;
    next[i++] = digit;
  }
  return { digits: next, focus: Math.min(i, next.length - 1) };
}
