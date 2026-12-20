<script lang="ts">
  import { formatBytes } from '../lib/format';
  import type { WorkflowFile } from '../models/WorkflowFile';

  let { files }: { files: WorkflowFile[] } = $props();
</script>

<ul class="files">
  {#each files as file, i (i)}
    <li><span>{file.name}</span><span class="num muted">{formatBytes(file.size)}</span></li>
  {/each}
</ul>

<style>
  .files {
    list-style: none;
    margin: 8px 0 0;
    padding: 0;
  }
  .files li {
    overflow-wrap: anywhere;
    display: flex;
    justify-content: space-between;
    gap: 12px;
    padding: 6px 0;
    border-bottom: 1px solid var(--line);
  }
</style>
