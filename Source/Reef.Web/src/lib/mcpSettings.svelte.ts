import { api } from './api';
import { notify } from './notify';
import type { McpSettings } from '../models/McpSettings';

export function mcpSettings() {
  let current = $state<McpSettings>();
  let busy = $state(false);
  async function load() {
    try {
      current = await api.get<McpSettings>('/api/admin/mcp');
    } catch (error) {
      notify.fail(error);
    }
  }
  async function toggle(input: HTMLInputElement, change: Partial<McpSettings>) {
    const previous = !input.checked;
    if (!(await save(change))) input.checked = previous;
  }
  async function save(change: Partial<McpSettings>) {
    return submit(() => api.put<McpSettings>('/api/admin/mcp', { ...current, ...change }));
  }
  async function saveSkill(originalName: string | null, document: string) {
    return submit(() => api.post<McpSettings>('/api/admin/mcp/skills', { revision: current?.revision, originalName, document }));
  }
  async function submit(write: () => Promise<McpSettings>) {
    if (!current || busy) return false;
    busy = true;
    try {
      current = await write();
      notify.success('MCP settings saved', { key: 'mcp-save' });
      return true;
    } catch (error) {
      notify.fail(error, 'mcp-save');
      return false;
    } finally {
      busy = false;
    }
  }
  return {
    get current() {
      return current;
    },
    get busy() {
      return busy;
    },
    load,
    save,
    saveSkill,
    toggle,
  };
}
