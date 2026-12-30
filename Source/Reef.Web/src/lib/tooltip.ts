import { computePosition, flip, offset, shift, type Placement } from '@floating-ui/dom';
import { fromAction } from 'svelte/attachments';

type Param = string | null | undefined | { text: string | null | undefined; placement?: Placement };

let tip: HTMLDivElement | null = null;
let owner: HTMLElement | null = null;

function element(): HTMLDivElement {
  if (!tip) {
    tip = document.createElement('div');
    tip.className = 'tip';
    tip.setAttribute('role', 'tooltip');
    tip.id = 'reef-tip';
    tip.hidden = true;
    document.body.append(tip);
  }
  return tip;
}

function normalize(param: Param): { text: string; placement: Placement } {
  if (param && typeof param === 'object') return { text: param.text ?? '', placement: param.placement ?? 'top' };
  return { text: param ?? '', placement: 'top' };
}

function tooltipAction(node: HTMLElement, param: Param) {
  let current = normalize(param);
  let pointerX: number | null = null;

  // An element wider than the tooltip anchors it to the pointer, because its center can be far away
  const anchor = (el: HTMLElement) => {
    const rect = node.getBoundingClientRect();
    if (pointerX === null || current.placement !== 'top' || rect.width <= el.offsetWidth) return node;
    const at = new DOMRect(pointerX, rect.top, 0, rect.height);
    return { contextElement: node, getBoundingClientRect: () => at };
  };

  const show = async () => {
    if (!current.text) return;
    const el = element();
    owner = node;
    el.textContent = current.text;
    el.hidden = false;
    node.setAttribute('aria-describedby', el.id);
    const { x, y } = await computePosition(anchor(el), el, {
      placement: current.placement,
      middleware: [offset(6), flip(), shift({ padding: 8 })],
    });
    if (owner === node) Object.assign(el.style, { left: `${x}px`, top: `${y}px` });
  };

  const hide = () => {
    if (owner !== node) return;
    owner = null;
    element().hidden = true;
    node.removeAttribute('aria-describedby');
  };

  const enter = (event: MouseEvent) => {
    pointerX = event.clientX;
    void show();
  };

  const move = (event: MouseEvent) => {
    pointerX = event.clientX;
    if (owner === node) void show();
  };

  const leave = () => {
    pointerX = null;
    hide();
  };

  const events: [string, (event: never) => void][] = [
    ['mouseenter', enter],
    ['mousemove', move],
    ['mouseleave', leave],
    ['focusin', show],
    ['focusout', hide],
    ['pointerdown', hide],
  ];
  events.forEach(([name, fn]) => node.addEventListener(name, fn as EventListener));

  return {
    update(next: Param) {
      current = normalize(next);
      if (owner !== node) return;
      if (current.text) show();
      else hide();
    },
    destroy() {
      hide();
      events.forEach(([name, fn]) => node.removeEventListener(name, fn as EventListener));
    },
  };
}

export const tooltip = (param: () => Param) => fromAction(tooltipAction, param);
