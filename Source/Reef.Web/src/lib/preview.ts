import { notify } from './notify';

export async function openPreview(render: () => Promise<{ title: string; content: string; format: string }>) {
  const tab = window.open('about:blank', '_blank');
  if (!tab) {
    notify.error('Allow pop-ups for Reef to open a preview.');
    return;
  }
  tab.opener = null;
  const doc = tab.document;
  doc.title = 'Preview';
  doc.body.textContent = 'Rendering preview…';
  try {
    const { title, content, format } = await render();
    if (tab.closed) return;
    doc.title = title;
    if (format === 'HTML') {
      const frame = doc.createElement('iframe');
      frame.title = title;
      frame.setAttribute('sandbox', '');
      frame.style.cssText = 'position:fixed;inset:0;width:100%;height:100%;border:0';
      frame.srcdoc = content;
      doc.body.replaceChildren(frame);
    } else {
      const blob =
        format === 'PDF'
          ? new Blob([Uint8Array.from(atob(content), (c) => c.charCodeAt(0))], { type: 'application/pdf' })
          : new Blob([content], { type: format === 'JSON' ? 'application/json' : 'text/plain;charset=utf-8' });
      const url = URL.createObjectURL(blob);
      tab.location.replace(url);
      setTimeout(() => URL.revokeObjectURL(url), 60000);
    }
  } catch (error) {
    tab.close();
    notify.fail(error, 'template-preview');
  }
}
