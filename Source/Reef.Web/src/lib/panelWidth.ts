export function panelWidth(key: string) {
  return {
    load: () => Number(localStorage.getItem(key)) || null,
    save(width: number | null) {
      if (width === null) localStorage.removeItem(key);
      else localStorage.setItem(key, String(width));
    },
  };
}
