import type { Workflow } from '../models/Workflow';
import type { WorkflowClip } from '../models/WorkflowClip';
import type { WorkflowNode } from '../models/WorkflowNode';
import type { WorkflowNote } from '../models/WorkflowNote';
import { nextId } from './graph';

export function clipOf(doc: Workflow, nodeIds: string[], noteIds: string[]): WorkflowClip {
  const picked = new Set(nodeIds);
  return {
    nodes: doc.nodes.filter((n) => picked.has(n.id)),
    edges: doc.edges.filter((e) => picked.has(e.from) && picked.has(e.to)),
    notes: (doc.notes ?? []).filter((n) => noteIds.includes(n.id)),
  };
}

export function readClip(text: string): WorkflowClip | null {
  try {
    const raw = JSON.parse(text) as Partial<WorkflowClip>;
    if (!Array.isArray(raw.nodes) && !Array.isArray(raw.notes)) return null;
    return {
      name: typeof raw.name === 'string' ? raw.name : undefined,
      nodes: raw.nodes ?? [],
      edges: Array.isArray(raw.edges) ? raw.edges : [],
      notes: Array.isArray(raw.notes) ? raw.notes : [],
    };
  } catch {
    return null;
  }
}

export function pasteClip(doc: Workflow, clip: WorkflowClip, at: { x: number; y: number }, known: (type: string) => boolean) {
  const nodes = clip.nodes.filter((n) => typeof n?.type === 'string' && known(n.type));
  const boxes = [...nodes, ...clip.notes];
  if (!boxes.length) return { nodes: [] as WorkflowNode[], notes: [] as WorkflowNote[], skipped: clip.nodes.length };
  const left = Math.min(...boxes.map((b) => b.x ?? 0));
  const top = Math.min(...boxes.map((b) => b.y ?? 0));
  const move = (b: { x?: number; y?: number }) => ({
    x: Math.round((at.x + (b.x ?? 0) - left) / 8) * 8,
    y: Math.round((at.y + (b.y ?? 0) - top) / 8) * 8,
  });
  const ids = new Map<string, string>();
  const added: WorkflowNode[] = [];
  for (const n of nodes) {
    const id =
      doc.nodes.some((x) => x.id === n.id) || added.some((x) => x.id === n.id) || !n.id
        ? nextId(n.type, { ...doc, nodes: [...doc.nodes, ...added] })
        : n.id;
    ids.set(n.id, id);
    added.push({ ...structuredClone(n), id, config: structuredClone(n.config ?? {}), ...move(n) });
  }
  const taken = new Set((doc.notes ?? []).map((n) => n.id));
  const notes = clip.notes.map((n) => {
    let i = taken.size + 1;
    while (taken.has(`note${i}`)) i++;
    taken.add(`note${i}`);
    return { id: `note${i}`, width: n.width ?? 240, height: n.height ?? 160, text: n.text ?? '', ...move(n) };
  });
  doc.nodes.push(...added);
  doc.edges.push(
    ...clip.edges
      .filter((e) => ids.has(e.from) && ids.has(e.to))
      .map((e) => ({ from: ids.get(e.from)!, fromPort: e.fromPort ?? 'main', to: ids.get(e.to)!, toPort: e.toPort ?? 'main' })),
  );
  (doc.notes ??= []).push(...notes);
  return { nodes: added, notes, skipped: clip.nodes.length - nodes.length };
}
