import { fireEvent, render, screen, waitFor } from '@testing-library/svelte';
import { afterEach, expect, it, vi } from 'vitest';
import McpTab from '../src/components/admin/McpTab.svelte';
import ContextTab from '../src/components/admin/ContextTab.svelte';
import McpClients from '../src/components/admin/McpClients.svelte';
import McpSwitch from '../src/workflow/McpSwitch.svelte';
import type { McpSettings } from '../src/models/McpSettings';

const defaults: McpSettings = {
  revision: 0,
  enabled: false,
  shareNewWorkflows: false,
  allowDrafts: false,
  allowScripts: false,
  workflows: {},
  sharePreferences: false,
  preferences: [],
  skills: {},
};

function backend(initial: Partial<McpSettings> = {}) {
  const state = { settings: { ...defaults, ...initial } };
  vi.stubGlobal('fetch', async (url: string, init: RequestInit = {}) => {
    if (url.endsWith('/workflows')) return Response.json([{ id: 'orders', name: 'Orders' }]);
    if (url.endsWith('/clients')) return Response.json([]);
    if (url.endsWith('/preference-suggestions')) return Response.json(['Use saved connections.']);
    if (url.endsWith('/skill')) return new Response('Discover shared Reef workflows.');
    if (init.method === 'PUT') {
      const saved = JSON.parse(String(init.body)) as McpSettings;
      state.settings = { ...saved, revision: saved.revision + 1 };
    }
    return Response.json(state.settings);
  });
  return state;
}

afterEach(() => vi.unstubAllGlobals());

it('turns on MCP and shares a workflow with one save', async () => {
  const state = backend();
  render(McpTab);
  await fireEvent.click(await screen.findByLabelText('MCP access enabled'));
  await fireEvent.click(screen.getByLabelText('Orders'));
  expect(state.settings.enabled).toBe(false);
  await fireEvent.click(screen.getByRole('button', { name: 'Save settings' }));
  await waitFor(() => expect(state.settings).toMatchObject({ revision: 1, enabled: true, workflows: { orders: true } }));
});

it('adds a suggested preference and shows the built-in skill', async () => {
  const state = backend();
  render(ContextTab);
  await fireEvent.click(await screen.findByRole('button', { name: 'New preference' }));
  await fireEvent.click(await screen.findByRole('button', { name: 'Use saved connections.' }));
  await fireEvent.click(screen.getByRole('button', { name: 'Save' }));
  await waitFor(() => expect(state.settings.preferences).toEqual(['Use saved connections.']));
  await fireEvent.click(await screen.findByRole('button', { name: 'View reef-workflows' }));
  expect(await screen.findByText('Discover shared Reef workflows.')).toBeTruthy();
});

it('shares a workflow from the editor only while MCP is on', async () => {
  const state = backend({ enabled: true });
  const first = render(McpSwitch, { workflowId: 'orders' });
  await fireEvent.click(await screen.findByLabelText('Available in MCP'));
  await waitFor(() => expect(state.settings.workflows).toEqual({ orders: true }));
  first.unmount();
  state.settings.enabled = false;
  render(McpSwitch, { workflowId: 'orders' });
  await new Promise((r) => setTimeout(r, 20));
  expect(screen.queryByLabelText('Available in MCP')).toBeNull();
});

it.each([
  [[], '{"mcp":"read"}'],
  [['Run workflows'], '{"mcp":"run"}'],
  [['Change workflows'], '{"mcp":"change"}'],
  [['Run workflows', 'Change workflows'], '{"mcp":"write"}'],
])('creates a client key with access %j', async (switches, permissions) => {
  let sent = '';
  vi.stubGlobal('fetch', async (_url: string, init: RequestInit = {}) => {
    if (init.method !== 'POST') return Response.json([]);
    sent = (JSON.parse(String(init.body)) as { permissions: string }).permissions;
    return Response.json({ apiKey: 'rf_test' });
  });
  HTMLDialogElement.prototype.showModal ??= function () {
    this.open = true;
  };
  render(McpClients);
  await fireEvent.click(screen.getByRole('button', { name: 'New client' }));
  await fireEvent.input(screen.getByLabelText('Name'), { target: { value: 'Claude' } });
  for (const label of switches) await fireEvent.click(screen.getByLabelText(label));
  await fireEvent.click(screen.getByRole('button', { name: 'Create key' }));
  await waitFor(() => expect(sent).toBe(permissions));
});

it('changes the access of an existing client', async () => {
  let sent: unknown;
  vi.stubGlobal('fetch', async (_url: string, init: RequestInit = {}) => {
    if (init.method !== 'PUT') return Response.json([{ id: 'c1', name: 'Claude', canRun: true, canChange: false }]);
    sent = JSON.parse(String(init.body));
    return new Response(null, { status: 204 });
  });
  HTMLDialogElement.prototype.showModal ??= function () {
    this.open = true;
  };
  HTMLDialogElement.prototype.close ??= function () {
    this.open = false;
  };
  render(McpClients);
  await fireEvent.click(await screen.findByRole('button', { name: 'Edit Claude' }));
  await fireEvent.click(screen.getByLabelText('Run workflows'));
  await fireEvent.click(screen.getByLabelText('Change workflows'));
  await fireEvent.click(screen.getByRole('button', { name: 'Save' }));
  await waitFor(() => expect(sent).toEqual({ canRun: false, canChange: true }));
});
