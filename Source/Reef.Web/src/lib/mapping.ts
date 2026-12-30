export type Path = (string | number)[];

const PATH_TYPE = 'application/x-reef-path';

export function generatePath(root: string, path: Path): string {
  return path.reduce<string>((result, part) => {
    if (typeof part === 'number') return `${result}[${part}]`;
    if (/^[a-z_][a-z0-9_]*$/i.test(part)) return `${result}.${part}`;
    return `${result}['${part.replace(/\\/g, '\\\\').replace(/'/g, "\\'")}']`;
  }, root);
}

export function startMapping(e: DragEvent, path: Path): void {
  e.dataTransfer?.setData('text/plain', `{{ ${generatePath('json', path)} }}`);
  e.dataTransfer?.setData(PATH_TYPE, JSON.stringify(path));
  if (e.dataTransfer) e.dataTransfer.effectAllowed = 'copy';
}

export function droppedPath(e: DragEvent): Path | null {
  const data = e.dataTransfer?.getData(PATH_TYPE);
  return data ? JSON.parse(data) : null;
}

// Other fields use the native text drop
export function dropColumn(e: DragEvent, format: string | undefined, current: string, commit: (value: string) => void): void {
  const path = ['column', 'columns', 'newColumn'].includes(format ?? '') ? droppedPath(e) : null;
  if (!path) return;
  e.preventDefault();
  if (format === 'newColumn') return commit(String(path.filter((part) => typeof part === 'string').at(-1)));
  const kept = format === 'columns' ? current.replace(/[\s,]+$/, '') : '';
  commit(kept ? `${kept}, ${path.join('.')}` : path.join('.'));
}

// The backend does not run expressions in these fields
export function refuseMapping(e: DragEvent, kind: string): void {
  if (!['json', 'list', 'number', 'password'].includes(kind) || !e.dataTransfer?.types.includes(PATH_TYPE)) return;
  e.preventDefault();
  e.dataTransfer.dropEffect = 'none';
}
