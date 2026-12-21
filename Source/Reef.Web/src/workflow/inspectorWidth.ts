import { panelWidth } from '../lib/panelWidth';

const MIN = 360;
const CANVAS = 400;

export const { load: loadInspectorWidth, save: saveInspectorWidth } = panelWidth('reef.inspectorWidth');

export const fitInspector = (width: number, editor: number): number => Math.max(MIN, Math.min(width, editor - CANVAS));
