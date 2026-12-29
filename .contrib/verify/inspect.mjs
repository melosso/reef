// Runs in the page: layout, names, contrast and target size of what is visible
export function inspect() {
  const visible = (el) => el.checkVisibility({ opacityProperty: true, visibilityProperty: true }) && el.getClientRects().length > 0;
  const name = (el) => (el.getAttribute('aria-label') || (el.getAttribute('aria-labelledby') ?? '').split(' ').map((i) => document.getElementById(i)?.textContent).join(' ').trim() || [...(el.labels ?? [])].map((l) => l.textContent).join(' ').trim() || el.innerText || el.textContent || el.title || el.placeholder || '').trim().replace(/\s+/g, ' ');
  const controls = [...document.querySelectorAll('a[href],button,input,select,textarea,[role=button],[role=tab],[role=switch],[role=menuitem],[contenteditable=true]')].filter((el) => visible(el) && !el.closest('altcha-widget,[inert]') && el.type !== 'hidden');
  const canvas = document.createElement('canvas').getContext('2d', { willReadFrequently: true });
  const rgb = (css) => {
    canvas.clearRect(0, 0, 1, 1);
    canvas.fillStyle = css;
    canvas.fillRect(0, 0, 1, 1);
    const [r, g, b, a] = canvas.getImageData(0, 0, 1, 1).data;
    return [r, g, b, a / 255];
  };
  const lum = ([r, g, b]) => [r, g, b].map((v) => ((v /= 255) <= 0.03928 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4)).reduce((s, v, i) => s + v * [0.2126, 0.7152, 0.0722][i], 0);
  const back = (el) => {
    const layers = [];
    for (let e = el; e; e = e.parentElement) {
      const c = rgb(getComputedStyle(e).backgroundColor);
      if (c[3] > 0) layers.push(c);
      if (c[3] === 1) break;
    }
    return layers.reverse().reduce((b, c) => b.map((v, i) => c[i] * c[3] + v * (1 - c[3])), [255, 255, 255]);
  };
  const contrast = new Set();
  const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
  while (walker.nextNode()) {
    const el = walker.currentNode.parentElement;
    if (!walker.currentNode.data.trim() || !el || !visible(el) || el.closest('[disabled],[aria-disabled=true],.svelte-flow__attribution,altcha-widget,[inert]')) continue;
    const style = getComputedStyle(el);
    const bg = back(el);
    const fg = rgb(style.color);
    const mixed = bg.map((v, i) => fg[i] * fg[3] + v * (1 - fg[3]));
    const [hi, lo] = [lum(mixed), lum(bg)].sort((a, b) => b - a);
    const ratio = (hi + 0.05) / (lo + 0.05);
    const size = parseFloat(style.fontSize);
    if (ratio < (size >= 24 || (size >= 18.66 && style.fontWeight >= 700) ? 3 : 4.5)) contrast.add(`${ratio.toFixed(2)} "${walker.currentNode.data.trim().slice(0, 30)}" ${el.tagName}.${el.className}`);
  }
  // WCAG 2.5.8: a small target passes when a 24 px circle on its centre touches no other target
  const boxes = controls.map((el) => [el, el.getBoundingClientRect()]);
  const crowded = (r, o) => {
    const [x, y] = [r.x + r.width / 2, r.y + r.height / 2];
    return Math.hypot(x - Math.max(o.left, Math.min(x, o.right)), y - Math.max(o.top, Math.min(y, o.bottom))) < 11.5;
  };
  const ids = [...document.querySelectorAll('[id]')].map((e) => e.id);
  return {
    unnamed: controls.filter((el) => !name(el)).map((el) => el.outerHTML.slice(0, 160)),
    small: boxes.filter(([el, r]) => (r.width < 24 || r.height < 24) && !el.closest('.svelte-flow') && el.tagName !== 'A' && !el.matches('.link')).filter(([el, r]) => boxes.some(([other, o]) => other !== el && !other.contains(el) && !el.contains(other) && crowded(r, o))).map(([el, r]) => `${name(el)} ${r.width.toFixed(0)}x${r.height.toFixed(0)}`),
    controls: controls.map((el) => `${el.getAttribute('role') ?? el.tagName.toLowerCase()}${el.type && el.tagName === 'INPUT' ? `:${el.type}` : ''} ${name(el).slice(0, 60)}`),
    links: [...document.querySelectorAll('a[href]')].map((a) => a.getAttribute('href')),
    overflow: document.documentElement.scrollWidth - innerWidth,
    headings: [...document.querySelectorAll('h1')].filter(visible).map((h) => h.textContent.trim()),
    contrast: [...contrast],
    duplicates: [...new Set(ids.filter((id, i) => ids.indexOf(id) !== i))],
    text: document.body.innerText.length,
    broken: /undefined|\[object Object\]|\bNaN\b|Invalid Date/.exec(document.body.innerText)?.[0],
  };
}
