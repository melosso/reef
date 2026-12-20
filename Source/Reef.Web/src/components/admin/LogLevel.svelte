<script lang="ts">
  import { type LucideIcon, AlertOctagon, CircleAlert, Info, Bug, TriangleAlert, Dot } from '@lucide/svelte';

  let { level }: { level: string } = $props();
  const icons: Record<string, LucideIcon> = {
    Fatal: AlertOctagon,
    Error: CircleAlert,
    Warning: TriangleAlert,
    Information: Info,
    Debug: Bug,
  };
  const Icon = $derived(icons[level] ?? Dot);
</script>

<span class="level" class:error={level === 'Error' || level === 'Fatal'} class:warning={level === 'Warning'}>
  <Icon size={14} />{level}
</span>

<style>
  .level {
    display: inline-flex;
    align-items: center;
    gap: 6px;
    color: var(--soft);
    font-weight: 500;
    vertical-align: middle;
  }
  .error {
    color: var(--err);
  }
  .warning {
    color: var(--warn);
  }
</style>
