<script lang="ts">
  import { tooltip } from '../lib/tooltip';

  let { onresize }: { onresize: (width: number | null) => void } = $props();

  const widthOf = (handle: HTMLElement) => handle.parentElement!.offsetWidth;

  function drag(e: PointerEvent) {
    if (e.button !== 0) return;
    const handle = e.currentTarget as HTMLElement;
    handle.setPointerCapture(e.pointerId);
    const start = e.clientX;
    const from = widthOf(handle);
    const move = (m: PointerEvent) => onresize(Math.round(from + start - m.clientX));
    handle.addEventListener('pointermove', move);
    handle.addEventListener('lostpointercapture', () => handle.removeEventListener('pointermove', move), { once: true });
  }

  function onkeydown(e: KeyboardEvent) {
    if (e.key !== 'ArrowLeft' && e.key !== 'ArrowRight') return;
    e.preventDefault();
    onresize(widthOf(e.currentTarget as HTMLElement) + (e.key === 'ArrowLeft' ? 24 : -24));
  }
</script>

<button
  type="button"
  class="grip"
  aria-label="Resize panel"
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
    left: -3px;
    width: 6px;
    padding: 0;
    border: 0;
    background: none;
    cursor: ew-resize;
    touch-action: none;
    z-index: 1;
  }
  .grip:hover,
  .grip:focus-visible {
    background: color-mix(in srgb, var(--accent) 40%, transparent);
    outline: none;
  }
</style>
