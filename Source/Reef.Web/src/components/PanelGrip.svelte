<script lang="ts">
  import { tooltip } from '../lib/tooltip';

  let {
    onresize,
    edge = 'left',
    label = 'Resize panel',
  }: {
    onresize: (width: number | null) => void;
    edge?: 'left' | 'right';
    label?: string;
  } = $props();

  const direction = $derived(edge === 'right' ? 1 : -1);

  const widthOf = (handle: HTMLElement) => handle.parentElement!.offsetWidth;

  function drag(e: PointerEvent) {
    if (e.button !== 0) return;
    const handle = e.currentTarget as HTMLElement;
    handle.setPointerCapture(e.pointerId);
    const start = e.clientX;
    const from = widthOf(handle);
    const move = (m: PointerEvent) => onresize(Math.round(from + direction * (m.clientX - start)));
    handle.addEventListener('pointermove', move);
    handle.addEventListener('lostpointercapture', () => handle.removeEventListener('pointermove', move), { once: true });
  }

  function onkeydown(e: KeyboardEvent) {
    if (e.key !== 'ArrowLeft' && e.key !== 'ArrowRight') return;
    e.preventDefault();
    onresize(widthOf(e.currentTarget as HTMLElement) + direction * (e.key === 'ArrowRight' ? 24 : -24));
  }
</script>

<button
  type="button"
  class={['grip', edge]}
  aria-label={label}
  {@attach tooltip(() => ({ text: 'Drag or use the arrow keys. Double-click to reset', placement: 'left' }))}
  onpointerdown={drag}
  ondblclick={() => onresize(null)}
  {onkeydown}
></button>

<style>
  .grip {
    position: absolute;
    top: 0;
    bottom: 0;
    width: 6px;
    padding: 0;
    border: 0;
    background: none;
    cursor: ew-resize;
    touch-action: none;
    z-index: 1;
  }
  .left {
    left: -3px;
  }
  .right {
    right: -3px;
  }
  .grip:hover {
    background: color-mix(in srgb, var(--accent) 40%, transparent);
  }
  .grip:focus-visible {
    background: var(--accent);
    outline: none;
  }
</style>
