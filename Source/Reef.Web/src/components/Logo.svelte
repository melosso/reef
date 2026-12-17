<script lang="ts">
  let { size = 22 }: { size?: number } = $props();
</script>

<svg viewBox="0 0 64 64" width={size} height={size} aria-hidden="true">
  <path
    fill="#0F766E"
    fill-rule="evenodd"
    d="M7 8a5 5 0 0 1 5-5h28a17 17 0 0 1 10.2 30.6L57.3 54a5 5 0 0 1-4 7h-7.8a5 5 0 0 1-4.4-2.6L35 37H21v19a5 5 0 0 1-5 5h-4a5 5 0 0 1-5-5ZM21 14h19a6.5 6.5 0 0 1 0 13H21Z"
  />
  <path fill="#5EEAD4" fill-rule="evenodd" d="M7 8a5 5 0 0 1 5-5h28a17 17 0 0 1 16.5 21L7 35ZM21 14h19a6.5 6.5 0 0 1 0 13H21Z" />
  <path fill="#134E4A" d="M7 52V40l49.5-16a17 17 0 0 1-6.3 9.6L35 37H21v9Z" />
</svg>

<style>
  svg {
    flex: none;
  }
</style>
