<script lang="ts">
  import { Copy } from '@lucide/svelte';
  import { copyText } from '../../lib/notify';

  let { id, title, value, ondone }: { id: string; title: string; value: string; ondone: () => void } = $props();
</script>

<div class="dbody fields">
  <h2 {id}>{title}</h2>
  <p class="muted">The key is displayed once. Keep it safe.</p>
  <div class="key">
    <strong class="secret">{value}</strong><button
      type="button"
      class="btn ghost icon"
      aria-label="Copy API key"
      onclick={() => copyText(value)}
    >
      <Copy size={14} />
    </button>
  </div>
</div>
<div class="dfoot"><button type="button" class="btn primary" onclick={ondone}>Done</button></div>

<style>
  .secret {
    overflow-wrap: anywhere;
  }
  .dbody {
    padding: 20px;
    min-width: 420px;
  }
  .dfoot {
    display: flex;
    justify-content: flex-end;
    gap: 8px;
    padding: 12px 20px;
    border-top: 1px solid var(--line);
  }
  .key {
    display: flex;
    align-items: center;
    gap: 8px;
    padding: 10px 12px;
    background: var(--bg);
    border: 1px solid var(--line);
    border-radius: var(--radius);
    word-break: break-all;
  }
</style>
