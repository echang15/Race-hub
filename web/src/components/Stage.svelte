<script lang="ts">
  import { onMount, type Snippet } from 'svelte';

  // A fixed-size design canvas (e.g. 1920×1080) scaled to fit the window, letterboxed.
  // Everything inside is laid out in design pixels, so the TV looks identical at 720p, 1080p or 4K.
  // With `safe`, the canvas fits inside the phone's safe area (notch / Dynamic Island / home bar).
  let {
    width = 1920,
    height = 1080,
    safe = false,
    children,
  }: { width?: number; height?: number; safe?: boolean; children: Snippet } = $props();

  let vw = $state(window.innerWidth);
  let vh = $state(window.innerHeight);
  let inset = $state({ top: 0, right: 0, bottom: 0, left: 0 });
  let probe = $state<HTMLDivElement>();

  const boxW = $derived(Math.max(1, vw - inset.left - inset.right));
  const boxH = $derived(Math.max(1, vh - inset.top - inset.bottom));
  const scale = $derived(Math.min(boxW / width, boxH / height));
  const cx = $derived(inset.left + boxW / 2);
  const cy = $derived(inset.top + boxH / 2);

  function measure() {
    vw = window.innerWidth;
    vh = window.innerHeight;
    if (safe && probe) {
      const cs = getComputedStyle(probe);
      inset = {
        top: parseFloat(cs.paddingTop) || 0,
        right: parseFloat(cs.paddingRight) || 0,
        bottom: parseFloat(cs.paddingBottom) || 0,
        left: parseFloat(cs.paddingLeft) || 0,
      };
    }
  }

  onMount(() => {
    measure();
    // iOS updates safe-area values a moment after rotation.
    const late = () => setTimeout(measure, 250);
    window.addEventListener('orientationchange', late);
    return () => window.removeEventListener('orientationchange', late);
  });
</script>

<svelte:window onresize={measure} />

<div class="viewport">
  {#if safe}<div class="probe" bind:this={probe}></div>{/if}
  <div class="stage" style="left:{cx}px;top:{cy}px;width:{width}px;height:{height}px;transform:translate(-50%, -50%) scale({scale});">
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
  .probe {
    position: fixed;
    inset: 0;
    visibility: hidden;
    pointer-events: none;
    padding: env(safe-area-inset-top) env(safe-area-inset-right) env(safe-area-inset-bottom) env(safe-area-inset-left);
  }
  .stage {
    position: absolute;
    transform-origin: center center;
  }
</style>
