// A busy button ignores clicks and Enter, so a slow save is sent once
function block(event: Event): void {
  const source = event instanceof SubmitEvent ? event.submitter : (event.target as Element).closest('[aria-busy]');
  if (source?.getAttribute('aria-busy') !== 'true') return;
  event.preventDefault();
  event.stopImmediatePropagation();
}

document.addEventListener('submit', block, true);
document.addEventListener('click', block, true);
