<script lang="ts">
  import { NodeResizer, type NodeProps } from '@xyflow/svelte';
  import { Trash2 } from '@lucide/svelte';
  import { tooltip } from '../lib/tooltip';

  interface NoteData {
    text: string;
    readonly: boolean;
    onedit: (text: string) => void;
    onresize: (size: { x: number; y: number; width: number; height: number }) => void;
    onremove: () => void;
  }

  let { data, selected }: NodeProps = $props();
  const note = $derived(data as unknown as NoteData);
  let editing = $state(false);

  function finish(e: Event) {
    editing = false;
    const text = (e.currentTarget as HTMLTextAreaElement).value;
    if (text !== note.text) note.onedit(text);
  }
</script>

<NodeResizer isVisible={selected && !note.readonly} minWidth={160} minHeight={80} onResizeEnd={(_, p) => note.onresize(p)} />
<div class={['note', { selected }]} role="note" ondblclick={() => !note.readonly && (editing = true)}>
  {#if selected && !note.readonly}
    <button type="button" class="remove nodrag" aria-label="Delete note" {@attach tooltip(() => 'Delete note')} onclick={note.onremove}>
      <Trash2 size={13} />
    </button>
  {/if}
  {#if editing && !note.readonly}
    <!-- svelte-ignore a11y_autofocus -->
    <textarea
      class="nodrag nowheel"
      autofocus
      value={note.text}
      onblur={finish}
      onkeydown={(e) => {
        if (e.key === 'Escape') (e.currentTarget as HTMLTextAreaElement).blur();
        e.stopPropagation();
      }}></textarea>
  {:else if note.text}
    <p>{note.text}</p>
  {:else}
    <p class="hint">Double click to write a note</p>
  {/if}
</div>

<style>
  .note {
    position: relative;
    width: 100%;
    height: 100%;
    padding: 12px 14px;
    background: var(--note);
    border: 1px solid var(--note-line);
    border-radius: var(--radius);
    color: var(--ink);
    font-size: 13px;
    line-height: 1.5;
    overflow: hidden;
  }
  p {
    margin: 0;
    white-space: pre-wrap;
    overflow-wrap: anywhere;
  }
  .hint {
    color: var(--muted);
  }
  textarea {
    width: 100%;
    height: 100%;
    border: 0;
    padding: 0;
    resize: none;
    background: transparent;
    color: inherit;
    font: inherit;
    outline: none;
  }
  .remove {
    position: absolute;
    top: 4px;
    right: 4px;
    display: inline-flex;
    padding: 4px;
    border: 0;
    border-radius: var(--radius);
    background: transparent;
    color: var(--soft);
    cursor: pointer;
  }
  .remove:hover {
    color: var(--err);
  }
</style>
