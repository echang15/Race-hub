<script lang="ts">
  import { onMount } from 'svelte';
  import { fly } from 'svelte/transition';
  import { live } from '../../lib/live.svelte';
  import { describeEvent } from '../../lib/events';
  import type { RaceEvent } from '../../lib/types';

  // Broadcast banners for big moments. The same events will drive WLED effects in phase 5, so the
  // screen and the lights stay in sync.

  interface BannerItem {
    id: number;
    priority: number;
    title: string;
    name?: string;
    detail?: string;
    color: string;
    ink: string;
    accent?: string;
    duration: number;
  }

  let current = $state<BannerItem | null>(null);
  let queue: BannerItem[] = [];
  let timer: ReturnType<typeof setTimeout> | null = null;
  let seq = 0;

  function toBanner(e: RaceEvent): BannerItem | null {
    const m = describeEvent(e, (id) => live.driver(id));
    return m ? { id: ++seq, ...m } : null;
  }

  function show(next: BannerItem) {
    current = next;
    if (timer) clearTimeout(timer);
    timer = setTimeout(() => {
      current = null;
      timer = setTimeout(() => {
        const n = queue.shift();
        if (n) show(n);
      }, 350);
    }, next.duration);
  }

  onMount(() => {
    const off = live.onEvent((e) => {
      const b = toBanner(e);
      if (!b) return;
      if (!current) show(b);
      else if (b.priority > current.priority) {
        queue.unshift(current);
        show(b);
      } else {
        queue.push(b);
        queue.sort((a, z) => z.priority - a.priority);
        queue = queue.slice(0, 3);
      }
    });
    return () => {
      off();
      if (timer) clearTimeout(timer);
    };
  });
</script>

<div class="slot">
  {#key current?.id}
    {#if current}
      <div class="banner" style="background:{current.color};color:{current.ink}" in:fly={{ y: 40, duration: 380 }} out:fly={{ y: -20, duration: 260 }}>
        {#if current.accent}<span class="accent" style="background:{current.accent}"></span>{/if}
        <span class="title">{current.title}</span>
        {#if current.name}<span class="name">{current.name}</span>{/if}
        {#if current.detail}<span class="detail num">{current.detail}</span>{/if}
      </div>
    {/if}
  {/key}
</div>

<style>
  .slot {
    position: absolute;
    left: 32px;
    top: 640px;
    width: 1116px;
    height: 76px;
    pointer-events: none;
    z-index: 10;
  }
  .banner {
    position: absolute;
    inset: 0;
    display: flex;
    align-items: center;
    gap: 22px;
    padding: 0 28px 0 0;
    border-radius: 10px;
    box-shadow: 0 12px 40px rgba(0, 0, 0, 0.45);
    overflow: hidden;
  }
  .accent {
    width: 14px;
    align-self: stretch;
  }
  .title {
    font-family: var(--font-cond);
    font-weight: 700;
    font-size: 34px;
    letter-spacing: 0.1em;
    text-transform: uppercase;
    padding-left: 8px;
  }
  .name {
    font-size: 34px;
    font-weight: 600;
  }
  .detail {
    margin-left: auto;
    font-size: 32px;
    font-weight: 600;
    white-space: pre;
  }
</style>
