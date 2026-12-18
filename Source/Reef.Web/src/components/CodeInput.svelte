<script lang="ts">
  import { onMount } from 'svelte';
  import { placeDigits } from '../lib/codeDigits';

  let { value = $bindable('') }: { value?: string } = $props();

  const LENGTH = 6;
  let digits = $state<string[]>(Array(LENGTH).fill(''));
  let boxes = $state<HTMLInputElement[]>([]);

  onMount(() => boxes[0]?.focus());

  $effect(() => {
    if (value === '' && digits.some(Boolean)) {
      digits = Array(LENGTH).fill('');
      boxes[0]?.focus();
    }
  });

  function input(e: Event, index: number) {
    const box = e.currentTarget as HTMLInputElement;
    const result = placeDigits(digits, index, box.value);
    digits = result.digits;
    box.value = digits[index];
    value = digits.join('');
    if (digits[index]) boxes[result.focus]?.focus();
  }

  function keydown(e: KeyboardEvent, index: number) {
    if (e.key === 'Backspace' && !digits[index] && index > 0) {
      e.preventDefault();
      digits[index - 1] = '';
      value = digits.join('');
      boxes[index - 1].focus();
    } else if (e.key === 'ArrowLeft' && index > 0) boxes[index - 1].focus();
    else if (e.key === 'ArrowRight' && index < LENGTH - 1) boxes[index + 1].focus();
  }
</script>

<div class="code" role="group" aria-label="Verification code">
  {#each digits as digit, i (i)}
    <input
      bind:this={boxes[i]}
      value={digit}
      oninput={(e) => input(e, i)}
      onkeydown={(e) => keydown(e, i)}
      onfocus={(e) => e.currentTarget.select()}
      inputmode="numeric"
      autocomplete={i === 0 ? 'one-time-code' : 'off'}
      aria-label={`Digit ${i + 1}`}
    />
  {/each}
</div>

<style>
  .code {
    display: grid;
    grid-template-columns: repeat(6, minmax(0, 1fr));
    gap: 8px;
  }
  .code input {
    height: 52px;
    padding: 0 !important;
    text-align: center;
    font-family: var(--mono);
    font-size: 22px !important;
    font-variant-numeric: tabular-nums;
  }
</style>
