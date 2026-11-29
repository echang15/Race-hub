<script lang="ts">
  import { onMount } from 'svelte';
  import { fly } from 'svelte/transition';
  import { live } from '../../lib/live.svelte';
  import { formatDelta, formatTime, invalidReasonText } from '../../lib/format';
  import { RESULT } from '../../lib/theme';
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
    const d = live.driver(e.driverId);
    const stage = e.kind === 'stage';
    switch (e.name) {
      case 'sessionRecord': {
        const prev = live.driver(e.previousHolderId);
        const parts = [formatTime(e.time)];
        if (e.deltaSB != null) parts.push(formatDelta(e.deltaSB));
        if (prev && prev.id !== d?.id) parts.push(`beats ${prev.code}`);
        return { id: ++seq, priority: 5, title: stage ? 'Fastest stage' : 'Fastest lap', name: d?.name, detail: parts.join('   '), color: RESULT.sessionBest.fill, ink: '#fff', accent: d?.color, duration: 5500 };
      }
      case 'personalBest':
        return { id: ++seq, priority: 4, title: 'Personal best', name: d?.name, detail: [formatTime(e.time), e.deltaPB != null ? formatDelta(e.deltaPB) : ''].join('   '), color: RESULT.personalBest.fill, ink: '#fff', accent: d?.color, duration: 4500 };
      case 'runInvalidated':
        return { id: ++seq, priority: 3, title: stage ? 'Stage invalid' : 'Lap deleted', name: d?.name, detail: invalidReasonText(e.reason), color: '#4a4d57', ink: '#fff', accent: d?.color, duration: 3500 };
      case 'driverChanged':
        if (!d) return null;
        return { id: ++seq, priority: 6, title: 'Driver change', name: d.name, detail: 'now driving', color: '#232838', ink: '#efefef', accent: d.color, duration: 4500 };
      case 'carReset':
        return { id: ++seq, priority: 2, title: 'Reset', name: d?.name, detail: e.value ? `${e.value} this stage` : '', color: '#d29e00', ink: '#0b0b0b', accent: d?.color, duration: 3000 };
      case 'bigImpact':
        return { id: ++seq, priority: 2, title: 'Big moment', name: d?.name, detail: e.value ? `${e.value.toFixed(1)} g` : '', color: '#c22d34', ink: '#fff', accent: d?.color, duration: 3000 };
      default:
        return null;
    }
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
