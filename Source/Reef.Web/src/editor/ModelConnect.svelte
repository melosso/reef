<script lang="ts">
  import { onMount } from 'svelte';
  import { api } from '../lib/api';
  import { notify } from '../lib/notify';
  import type { ModelEndpoint } from '../models/ModelEndpoint';
  import type { OptionRecord } from '../models/OptionRecord';

  let { taken, onsaved }: { taken: (name: string) => boolean; onsaved: (secret: OptionRecord, path: string) => void } = $props();

  const CUSTOM: ModelEndpoint = { name: 'Custom endpoint', host: '', local: true };
  let endpoints = $state.raw<ModelEndpoint[]>([CUSTOM]);
  let picked = $state('');
  let key = $state('');
  let address = $state('');
  let saving = $state(false);
  const endpoint = $derived(endpoints.find((e) => e.name === picked));

  onMount(() => {
    api
      .get<ModelEndpoint[]>('/api/secrets/model-providers')
      .then((all) => (endpoints = [...all, CUSTOM]))
      .catch((e) => notify.fail(e));
  });

  function pick(name: string) {
    picked = name;
    address = endpoint?.host ?? '';
  }

  // The path of a custom address is a setting of the step: a secret has only a host
  function split(text: string): { host: string; path: string } {
    const url = URL.parse(text.includes('://') ? text : `https://${text}`);
    return url ? { host: url.origin, path: url.pathname.replace(/\/+$/, '') } : { host: text, path: '' };
  }

  async function save() {
    if (!endpoint) return;
    let name = endpoint.name;
    for (let i = 2; taken(name); i++) name = `${endpoint.name} ${i}`;
    const { host, path } = split(address.trim());
    const body = { name, type: 'Bearer', value: key || (endpoint.local ? 'none' : ''), host };
    saving = true;
    try {
      const { id } = await api.post<{ id: string }>('/api/secrets', body);
      notify.success(`${name} saved`);
      onsaved({ id, name, type: body.type, host }, path);
    } catch (e) {
      notify.fail(e);
    } finally {
      saving = false;
    }
  }
</script>

<div class="connect" role="group" aria-label="New provider">
  <select aria-label="Provider" value={picked} onchange={(e) => pick(e.currentTarget.value)}>
    <option value="" disabled>Choose a provider</option>
    {#each endpoints as e (e.name)}<option value={e.name}>{e.name}</option>{/each}
  </select>
  {#if endpoint}
    {#if endpoint.local}
      <input type="text" aria-label="Address" placeholder="https://llm.example.com/v1" spellcheck="false" bind:value={address} />
    {/if}
    <input
      type="password"
      aria-label="API key"
      placeholder={endpoint.local ? 'API key (optional)' : 'API key'}
      autocomplete="new-password"
      bind:value={key}
    />
    <button type="button" class="btn" disabled={!address.trim() || (!key && !endpoint.local)} aria-busy={saving} onclick={save}>
      Save key
    </button>
  {/if}
</div>

<style>
  .connect {
    display: grid;
    gap: 8px;
  }
  .btn {
    justify-self: end;
  }
</style>
