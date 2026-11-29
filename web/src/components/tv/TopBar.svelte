<script lang="ts">
  import { live } from '../../lib/live.svelte';
  import { formatTime } from '../../lib/format';

  const session = $derived(live.session);
  const timing = $derived(live.timing);
  const best = $derived(timing?.sessionBest);
  const holder = $derived(live.driver(best?.driverId));
  const kindLabel = $derived(session?.kind === 'stage' ? 'Rally stage' : 'Circuit');
</script>

<header class="top">
  <div class="brand">
    <span class="mark"></span>
    <span class="word">RACE HUB</span>
  </div>

  <div class="where">
    {#if session?.hasData}
      <span class="track">{session.trackName}</span>
      <span class="sep">·</span>
      <span class="car">{session.carName}</span>
      <span class="kind label">{kindLabel}</span>
    {:else}
      <span class="track waiting">Waiting for telemetry…</span>
    {/if}
  </div>

  <div class="best">
    {#if best?.time != null}
      <span class="label">Session best</span>
      <span class="time num">{formatTime(best.time)}</span>
      {#if holder}
        <span class="holder"><i style="background:{holder.color}"></i>{holder.code}</span>
      {/if}
      {#if timing?.sessionTheoreticalBest != null}
        <span class="label theo">Theoretical</span>
        <span class="theo-time num">{formatTime(timing.sessionTheoreticalBest)}</span>
      {/if}
    {:else}
      <span class="label">No time set yet</span>
    {/if}
    <span class="conn" class:on={live.connected} title={live.connected ? 'Connected' : 'Reconnecting'}></span>
  </div>
</header>

<style>
  .top {
    position: absolute;
    left: 32px;
    right: 32px;
    top: 24px;
    height: 64px;
    display: flex;
    align-items: center;
    gap: 28px;
    padding: 0 24px;
    background: var(--panel);
    border-radius: 10px;
  }
  .brand {
    display: flex;
    align-items: center;
    gap: 12px;
  }
  .mark {
    width: 10px;
    height: 34px;
    border-radius: 3px;
    background: linear-gradient(180deg, #9061f9, #338ced);
  }
  .word {
    font-family: var(--font-cond);
    font-weight: 700;
    font-size: 30px;
    letter-spacing: 0.12em;
  }
  .where {
    flex: 1;
    display: flex;
    align-items: baseline;
    gap: 12px;
    font-size: 26px;
    min-width: 0;
    white-space: nowrap;
    overflow: hidden;
  }
  .track {
    font-weight: 600;
  }
  .waiting {
    color: var(--ink-3);
    font-weight: 500;
  }
  .sep,
  .car {
    color: var(--ink-2);
  }
  .kind {
    margin-left: 8px;
    font-size: 18px;
    padding: 3px 10px;
    border: 1px solid var(--line);
    border-radius: 6px;
  }
  .best {
    display: flex;
    align-items: baseline;
    gap: 12px;
    white-space: nowrap;
  }
  .best .label {
    font-size: 18px;
  }
  .time {
    font-size: 30px;
    font-weight: 600;
  }
  .holder {
    display: inline-flex;
    align-items: center;
    gap: 8px;
    font-family: var(--font-cond);
    font-weight: 700;
    font-size: 24px;
    letter-spacing: 0.06em;
  }
  .holder i {
    width: 6px;
    height: 22px;
    border-radius: 2px;
    align-self: center;
  }
  .theo {
    margin-left: 14px;
  }
  .theo-time {
    font-size: 22px;
    color: var(--ink-2);
  }
  .conn {
    align-self: center;
    width: 12px;
    height: 12px;
    border-radius: 50%;
    margin-left: 10px;
    background: #c22d34;
    box-shadow: 0 0 0 3px rgba(194, 45, 52, 0.25);
  }
  .conn.on {
    background: #1db865;
    box-shadow: 0 0 0 3px rgba(29, 184, 101, 0.2);
  }
</style>
