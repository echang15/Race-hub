<script lang="ts">
  import { onMount } from 'svelte';
  import { fly } from 'svelte/transition';
  import { live } from '../../lib/live.svelte';
  import { describeEvent, type EventMessage } from '../../lib/events';

  // Compact event toasts for the phone (same wording as the TV banners).
  let current = $state<(EventMessage & { id: number }) | null>(null);
  let timer: ReturnType<typeof setTimeout> | null = null;
  let seq = 0;

  onMount(() => {
    const off = live.onEvent((e) => {
      const m = describeEvent(e, (id) => live.driver(id));
      if (!m) return;
      if (current && current.priority > m.priority) return;
      current = { ...m, id: ++seq };
      if (timer) clearTimeout(timer);
      timer = setTimeout(() => (current = null), Math.min(m.duration, 3500));
    });
    return () => {
      off();
      if (timer) clearTimeout(timer);
    };
  });
</script>

{#key current?.id}
  {#if current}
    <div class="toast" style="background:{current.color};color:{current.ink}" in:fly={{ y: -30, duration: 250 }} out:fly={{ y: -20, duration: 200 }}>
      {#if current.accent}<span class="accent" style="background:{current.accent}"></span>{/if}
      <span class="title">{current.title}</span>
      {#if current.detail}<span class="detail num">{current.detail}</span>{/if}
    </div>
  {/if}
{/key}

<style>
  .toast {
    position: absolute;
    left: 140px;
    right: 140px;
    top: 30px;
    height: 58px;
    display: flex;
    align-items: center;
    gap: 16px;
    padding-right: 18px;
    border-radius: 10px;
    overflow: hidden;
    z-index: 40;
    box-shadow: 0 10px 30px rgba(0, 0, 0, 0.5);
  }
  .accent {
    width: 10px;
    align-self: stretch;
  }
  .title {
    font-family: var(--font-cond);
    font-weight: 700;
    font-size: 28px;
    letter-spacing: 0.08em;
    text-transform: uppercase;
    padding-left: 6px;
  }
  .detail {
    margin-left: auto;
    font-size: 26px;
    font-weight: 600;
    white-space: pre;
  }
</style>
