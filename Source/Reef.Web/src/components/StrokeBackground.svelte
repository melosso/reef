<script lang="ts">
  import { strokeBackground } from '../lib/strokeBackground';

  let { subtle = false }: { subtle?: boolean } = $props();
</script>

<canvas class={{ subtle }} aria-hidden="true" {@attach (canvas) => strokeBackground(canvas, subtle ? 4200 : 3000)}></canvas>

<style>
  .subtle {
    --stroke-ground: var(--surface);
    opacity: 0.5;
    mask-image: radial-gradient(ellipse closest-side, transparent 42%, black 74%, transparent 100%);
  }
  canvas {
    --stroke-ground: var(--bg);
    position: absolute;
    inset: 0;
    width: 100%;
    height: 100%;
    pointer-events: none;
    z-index: -1;
    color: var(--cta);
    opacity: 0.72;
    background:
      linear-gradient(var(--stroke-ground) 4px, transparent 4px 11px, var(--stroke-ground) 11px) 0 0 / 10px 16px,
      linear-gradient(90deg, transparent 4px, var(--dot) 4px 5px, transparent 5px) 0 0 / 10px 16px;
  }
</style>
