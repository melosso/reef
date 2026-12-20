type Point = { x: number; y: number };

// Right drag pans the canvas, and Linux fires contextmenu on press, so the menu opens on release
export function rightClick(node: HTMLElement, open: (at: Point, target: Element) => boolean) {
  let start: (Point & { target: Element }) | null = null;
  let last = -Infinity;
  const native = (target: Element) => !!target.closest('input, textarea, [contenteditable], .svelte-flow__panel');

  const down = (e: PointerEvent) => {
    if (e.button !== 2 || e.pointerType === 'touch') return;
    start = { x: e.clientX, y: e.clientY, target: e.target as Element };
    last = performance.now();
  };
  const up = (e: PointerEvent) => {
    if (e.button !== 2 || !start) return;
    const { x, y, target } = start;
    start = null;
    last = performance.now();
    if (!native(target) && Math.hypot(e.clientX - x, e.clientY - y) < 5) open({ x: e.clientX, y: e.clientY }, target);
  };
  const menu = (e: MouseEvent) => {
    const target = e.target as Element;
    if (native(target)) return;
    if (start || performance.now() - last < 500) {
      e.preventDefault();
      return;
    }
    const box = target.getBoundingClientRect();
    const at = e.clientX || e.clientY ? { x: e.clientX, y: e.clientY } : { x: box.left + box.width / 2, y: box.top + box.height / 2 };
    if (open(at, target)) e.preventDefault();
  };

  node.addEventListener('pointerdown', down, true);
  window.addEventListener('pointerup', up, true);
  node.addEventListener('contextmenu', menu, true);
  return {
    destroy() {
      node.removeEventListener('pointerdown', down, true);
      window.removeEventListener('pointerup', up, true);
      node.removeEventListener('contextmenu', menu, true);
    },
  };
}
