<script lang="ts">
  import { onMount } from 'svelte';

  let canvas: HTMLCanvasElement;

  onMount(() => {
    const context = canvas.getContext('2d');
    if (!context) return;

    const motion = window.matchMedia('(prefers-reduced-motion: reduce)');
    const cells = new Map<number, { x: number; y: number; angle: number; strength: number; start: number; time: number }>();
    const radius = 72;
    const duration = 3000;
    let frame = 0;
    let previous: PointerEvent | undefined;

    function draw(now: number) {
      if (!context) return;
      const style = getComputedStyle(canvas);
      context.clearRect(0, 0, canvas.clientWidth, canvas.clientHeight);
      context.fillStyle = style.getPropertyValue('--bg');
      context.strokeStyle = style.color;
      for (const [key, cell] of cells) {
        const { x, y, angle, strength, time } = cell;
        const age = Math.max(0, now - time) / duration;
        if (age >= 1) {
          cells.delete(key);
          continue;
        }
        const rise = Math.min(1, Math.max(0, now - cell.start) / 320);
        const weight = strength * (1 - (1 - rise) ** 3) * (1 - age * age * (3 - 2 * age));
        const tilt = angle * weight;
        const dx = Math.sin(tilt) * 3.5;
        const dy = Math.cos(tilt) * 3.5;
        context.globalAlpha = Math.min(1, weight * 6);
        context.fillRect(x - 2, y - 5, 4, 10);
        context.globalAlpha *= 0.18 + weight * 0.48;
        context.beginPath();
        context.moveTo(x - dx, y - dy);
        context.lineTo(x + dx, y + dy);
        context.stroke();
      }
      frame = cells.size ? requestAnimationFrame(draw) : 0;
    }

    function move(event: PointerEvent) {
      const last = previous;
      previous = event;
      if (!last || motion.matches || event.pointerType === 'touch') return;
      const dx = event.clientX - last.clientX;
      const dy = event.clientY - last.clientY;
      if (!dx && !dy) return;

      const bounds = canvas.getBoundingClientRect();
      const angle = Math.atan2(dx * (dy < 0 ? -1 : 1), Math.abs(dy));
      const steps = Math.ceil(Math.hypot(dx, dy) / 20);
      for (let step = 1; step <= steps; step++) {
        const cx = last.clientX + (dx * step) / steps - bounds.left;
        const cy = last.clientY + (dy * step) / steps - bounds.top;
        for (let x = Math.floor((cx - radius) / 10) * 10 + 4.5; x < cx + radius; x += 10) {
          for (let y = Math.floor((cy - radius) / 16) * 16 + 8; y < cy + radius; y += 16) {
            const distance = Math.hypot(x - cx, y - cy) / radius;
            if (distance >= 1) continue;
            const key = y * (bounds.width + 2 * radius) + x;
            const strength = Math.cos((distance * Math.PI) / 2);
            const old = cells.get(key);
            if (old && old.strength * (1 - (event.timeStamp - old.time) / duration) > strength) continue;
            cells.set(key, { x, y, angle, strength, start: old?.start ?? event.timeStamp, time: event.timeStamp });
          }
        }
      }
      if (!frame) frame = requestAnimationFrame(draw);
    }

    function leave() {
      previous = undefined;
    }

    function reset() {
      leave();
      cells.clear();
      cancelAnimationFrame(frame);
      frame = 0;
      const scale = window.devicePixelRatio;
      canvas.width = canvas.clientWidth * scale;
      canvas.height = canvas.clientHeight * scale;
      context?.setTransform(scale, 0, 0, scale, 0, 0);
    }

    const observer = new ResizeObserver(reset);
    observer.observe(canvas);
    motion.addEventListener('change', reset);
    window.addEventListener('pointermove', move);
    document.addEventListener('pointerleave', leave);
    return () => {
      observer.disconnect();
      motion.removeEventListener('change', reset);
      window.removeEventListener('pointermove', move);
      document.removeEventListener('pointerleave', leave);
      cancelAnimationFrame(frame);
    };
  });
</script>

<canvas aria-hidden="true" bind:this={canvas}></canvas>

<style>
  canvas {
    position: absolute;
    inset: 0;
    width: 100%;
    height: 100%;
    pointer-events: none;
    z-index: -1;
    color: var(--cta);
    opacity: 0.72;
    background:
      linear-gradient(var(--bg) 4px, transparent 4px 11px, var(--bg) 11px) 0 0 / 10px 16px,
      linear-gradient(90deg, transparent 4px, var(--dot) 4px 5px, transparent 5px) 0 0 / 10px 16px;
  }
</style>
