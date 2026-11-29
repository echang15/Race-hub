<script lang="ts">
  import type { Snippet } from 'svelte';

  // A fixed-size design canvas (e.g. 1920×1080) scaled to fit the window, letterboxed.
  // Everything inside is laid out in design pixels, so the TV looks identical at 720p, 1080p or 4K.
  let { width = 1920, height = 1080, children }: { width?: number; height?: number; children: Snippet } = $props();

  let vw = $state(window.innerWidth);
  let vh = $state(window.innerHeight);
  const scale = $derived(Math.min(vw / width, vh / height));

  function onResize() {
    vw = window.innerWidth;
    vh = window.innerHeight;
  }
</script>

<svelte:window onresize={onResize} />

<div class="viewport">
  <div class="stage" style="width:{width}px;height:{height}px;transform:translate(-50%, -50%) scale({scale});">
    {@render children()}
  </div>
</div>

<style>
  .viewport {
    position: fixed;
    inset: 0;
    overflow: hidden;
    background: var(--page);
  }
  .stage {
    position: absolute;
    left: 50%;
    top: 50%;
    transform-origin: center center;
  }
</style>
