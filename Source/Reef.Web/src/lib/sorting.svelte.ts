type Value = string | number | null | undefined;

interface Sort {
  key: string;
  dir: 1 | -1;
}

function load(storage: string): Sort | null {
  try {
    const saved = JSON.parse(localStorage.getItem(storage) ?? 'null') as Sort | null;
    return saved && typeof saved.key === 'string' ? { key: saved.key, dir: saved.dir === -1 ? -1 : 1 } : null;
  } catch {
    return null;
  }
}

const empty = (value: Value) => value === null || value === undefined || value === '';

// Ascending, then descending, then the default order. The choice is kept per table.
export function sorting(table: string) {
  const storage = `reef_sort_${table}`;
  let current = $state(load(storage));
  const aria = (key: string) => (current?.key !== key ? undefined : current.dir === 1 ? ('ascending' as const) : ('descending' as const));
  return {
    aria,
    toggle(key: string) {
      const order = aria(key);
      current = order === 'descending' ? null : { key, dir: order ? -1 : 1 };
      try {
        localStorage.setItem(storage, JSON.stringify(current));
      } catch {}
    },
    get query() {
      return { sort: current?.key, descending: current?.dir === -1 ? 'true' : undefined };
    },
    apply<T>(rows: T[], values: Record<string, (row: T) => Value>): T[] {
      const value = current && values[current.key];
      if (!current || !value) return rows;
      const { dir } = current;
      return [...rows].sort((left, right) => {
        const [a, b] = [value(left), value(right)];
        if (empty(a) || empty(b)) return Number(empty(a)) - Number(empty(b));
        return (
          (typeof a === 'number' && typeof b === 'number' ? a - b : String(a).localeCompare(String(b), undefined, { numeric: true })) * dir
        );
      });
    },
  };
}
