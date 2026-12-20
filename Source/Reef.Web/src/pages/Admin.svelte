<script lang="ts">
  import Page from '../components/Page.svelte';
  import ApiKeysTab from '../components/admin/ApiKeysTab.svelte';
  import AuditTab from '../components/admin/AuditTab.svelte';
  import DangerTab from '../components/admin/DangerTab.svelte';
  import EmailTemplatesTab from '../components/admin/EmailTemplatesTab.svelte';
  import InterpretersTab from '../components/admin/InterpretersTab.svelte';
  import LogsTab from '../components/admin/LogsTab.svelte';
  import McpTab from '../components/admin/McpTab.svelte';
  import ContextTab from '../components/admin/ContextTab.svelte';
  import NotificationsTab from '../components/admin/NotificationsTab.svelte';
  import OidcTab from '../components/admin/OidcTab.svelte';
  import SystemTab from '../components/admin/SystemTab.svelte';
  import UsersTab from '../components/admin/UsersTab.svelte';
  import { adminSections } from '../lib/adminSections';
  import { match, route } from '../lib/router.svelte';
  import type { Component } from 'svelte';

  const TABS: Record<string, Component> = {
    system: SystemTab,
    logs: LogsTab,
    mcp: McpTab,
    context: ContextTab,
    audit: AuditTab,
    users: UsersTab,
    'api-keys': ApiKeysTab,
    oidc: OidcTab,
    notifications: NotificationsTab,
    'email-templates': EmailTemplatesTab,
    interpreters: InterpretersTab,
    danger: DangerTab,
  };
  const ALL = adminSections.flatMap((g) => g.tabs);

  const tab = $derived(ALL.find((t) => t.id === match('/admin/:tab', route.path)?.tab) ?? ALL[0]);
</script>

<Page crumbs={[{ label: 'Admin', href: '/admin' }, { label: tab.label }]} wide>
  <div class="page-body admin">
    {#key tab.id}
      {const Tab = $derived(TABS[tab.id])}
      <Tab />
    {/key}
  </div>
</Page>
