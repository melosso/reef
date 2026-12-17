import type { Component } from 'svelte';

type Module = { default: Component };
const modules = new Map<() => Promise<Module>, Module>();

export const loadPage = (loader: () => Promise<Module>): Module | Promise<Module> =>
  modules.get(loader) ?? loader().then((m) => (modules.set(loader, m), m));
