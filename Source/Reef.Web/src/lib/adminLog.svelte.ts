import { request } from './api';
import { notify } from './notify';

export function adminLog<T>(endpoint: string, query: () => string, live: () => boolean = () => false) {
  const clock = new Intl.DateTimeFormat(undefined, { timeStyle: 'medium' });
  let page = $state.raw<T>();
  let revision = $state(0);
  const state = $state({
    busy: false,
    failed: false,
    updated: '',
    get page() {
      return page;
    },
    refresh() {
      revision++;
    },
  });

  $effect(() => {
    const controller = new AbortController();
    const { signal } = controller;
    const repeat = live();
    let timer: ReturnType<typeof setTimeout>;
    void revision;
    state.busy = true;
    request<T>('GET', `/api/admin/${endpoint}?${query()}`, undefined, { signal })
      .then((response) => {
        if (signal.aborted) return;
        page = response;
        state.failed = false;
        state.updated = clock.format();
      })
      .catch((e) => {
        if (signal.aborted) return;
        state.failed = true;
        notify.fail(e, endpoint);
      })
      .finally(() => {
        if (signal.aborted) return;
        state.busy = false;
        if (repeat) timer = setTimeout(state.refresh, 5000);
      });
    return () => {
      controller.abort();
      clearTimeout(timer);
    };
  });

  return state;
}
