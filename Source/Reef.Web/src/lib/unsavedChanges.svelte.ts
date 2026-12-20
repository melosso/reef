import { untrack } from 'svelte';
import { confirm } from './confirm.svelte';
import { setLeaveGuard } from './router.svelte';

export function unsavedChanges(read: () => unknown) {
  const snapshot = () => untrack(() => JSON.stringify(read()));
  let saved = $state<string>();
  const current = $derived(read());
  const dirty = $derived(current != null && saved !== undefined && JSON.stringify(current) !== saved);

  function markSaved(value = snapshot()) {
    saved = value;
  }

  function canDiscard() {
    return (
      !dirty ||
      confirm({
        title: 'Leave without saving?',
        message: 'Your unsaved changes will be lost.',
        confirm: 'Discard changes',
        danger: true,
      })
    );
  }

  $effect(() => {
    if (!dirty) return;
    const warn = (event: BeforeUnloadEvent) => event.preventDefault();
    setLeaveGuard(canDiscard);
    window.addEventListener('beforeunload', warn);
    return () => {
      setLeaveGuard(null);
      window.removeEventListener('beforeunload', warn);
    };
  });

  return { snapshot, markSaved, canDiscard };
}
