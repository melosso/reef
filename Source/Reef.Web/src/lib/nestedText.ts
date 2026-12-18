const MAX_LINES = 30;

function walk(value: unknown, depth: number, out: string[]) {
  const entries = Array.isArray(value) ? value.map((v, i) => [String(i), v] as const) : Object.entries(value as object);
  for (const [key, v] of entries) {
    if (out.length > MAX_LINES) return;
    const pad = '  '.repeat(depth);
    if (v !== null && typeof v === 'object' && depth < 3) {
      out.push(`${pad}${key}`);
      walk(v, depth + 1, out);
    } else out.push(`${pad}${key}: ${v !== null && typeof v === 'object' ? JSON.stringify(v) : String(v ?? '')}`);
  }
}

// Objects and arrays as indented key: value lines, cut after 30 lines
export function nestedText(value: object): string {
  const out: string[] = [];
  walk(value, 0, out);
  return out.length > MAX_LINES ? [...out.slice(0, MAX_LINES), '…'].join('\n') : out.join('\n');
}
