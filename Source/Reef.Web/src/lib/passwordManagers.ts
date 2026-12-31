// 1Password, Bitwarden, LastPass, Proton Pass and Dashlane skip fields with these attributes. Bitwarden needs its user to allow it
const IGNORE = {
  'data-1p-ignore': 'true',
  'data-bwignore': 'true',
  'data-lpignore': 'true',
  'data-protonpass-ignore': 'true',
  'data-form-type': 'other',
};

function mark(root: Element): void {
  const fields = 'form, input, textarea';
  for (const el of [...(root.matches(fields) ? [root] : []), ...root.querySelectorAll(fields)])
    for (const [name, value] of Object.entries(IGNORE)) el.setAttribute(name, value);
}

export function ignorePasswordManagers(): () => void {
  mark(document.body);
  const observer = new MutationObserver((changes) => {
    for (const change of changes) for (const node of change.addedNodes) if (node instanceof Element) mark(node);
  });
  observer.observe(document.body, { childList: true, subtree: true });
  return () => observer.disconnect();
}
