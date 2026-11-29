<script lang="ts">
  import { onMount } from 'svelte';
  import Stage from '../components/Stage.svelte';
  import DriverPicker from '../components/driver/DriverPicker.svelte';
  import Toast from '../components/driver/Toast.svelte';
  import { everyFrame, live } from '../lib/live.svelte';
  import { formatDelta, formatTime, gearLabel, invalidReasonText, pct, segmentName } from '../lib/format';
  import { DELTA, PEDAL, RESULT, RPM } from '../lib/theme';
  import type { SegmentResult } from '../lib/types';

  // Driver display for an iPhone mounted on the rig (landscape). Glanceable: big delta, clock, gear,
  // shift lights, sector colours. Tap the name to change driver.

  const W = 820;
  const H = 390;
  const RPM_CELLS = 20;

  let pickerOpen = $state(false);
  let portrait = $state(window.innerHeight > window.innerWidth);

  let timerEl: HTMLSpanElement;
  let deltaEl: HTMLSpanElement;
  let deltaBox: HTMLDivElement;
  let leadEl: HTMLSpanElement;
  let gearEl: HTMLSpanElement;
  let speedEl: HTMLSpanElement;
  let rpmCells: HTMLDivElement[] = [];
  let pedalFills: Record<'clu' | 'brk' | 'thr', HTMLDivElement> = {} as never;

  let hold = $state<{ time: number; result: SegmentResult; deltaPB?: number; until: number } | null>(null);

  const timing = $derived(live.timing);
  const kind = $derived(timing?.kind ?? live.session?.kind ?? 'circuit');
  const driver = $derived(live.activeDriver);
  const leader = $derived(live.driver(timing?.sessionBest?.driverId));

  const phaseLabel = $derived.by(() => {
    if (hold) return hold.result === 'invalid' ? 'Deleted' : 'Finished';
    switch (timing?.phase) {
      case 'running': return kind === 'stage' ? 'Stage' : `Lap ${timing?.runNumber ?? ''}`;
      case 'outLap': return timing?.inPit ? 'Pit lane' : 'Out lap';
      case 'preStart': return 'At the start';
      case 'finished': return 'Finished';
      default: return live.session?.hasData ? 'Waiting' : 'No game';
    }
  });

  const positionLine = $derived.by(() => {
    const rows = live.leaderboard?.rows ?? [];
    const me = rows.find((r) => r.driverId === driver?.id);
    if (!me || me.best == null) return 'No time yet';
    if (me.pos === 1) {
      const second = rows.find((r) => r.pos === 2);
      return second?.gap != null ? `P1 · leads by ${second.gap.toFixed(3)}` : 'P1';
    }
    const lead = live.driver(rows[0]?.driverId);
    return `P${me.pos} · ${formatDelta(me.gap)} to ${lead?.code ?? 'P1'}`;
  });

  const segs = $derived.by(() => {
    if (hold && timing?.last) return timing.last.segments.map((s, i) => ({ index: i, time: s.time, result: s.result, pb: undefined as number | undefined }));
    return (timing?.segments ?? []).map((s) => ({ index: s.index, time: s.time, result: s.result, pb: s.pb }));
  });

  onMount(() => {
    live.connect(30);
    document.title = 'Race Hub — Driver';
    const onResize = () => (portrait = window.innerHeight > window.innerWidth);
    window.addEventListener('resize', onResize);

    const offEvent = live.onEvent((e) => {
      if (e.name === 'runCompleted' && e.time != null)
        hold = { time: e.time, result: e.result, deltaPB: e.deltaPB, until: performance.now() + 5000 };
      if (e.name === 'driverChanged' || e.name === 'sessionReset' || e.name === 'trackChanged') hold = null;
    });

    const offFrame = everyFrame((now) => {
      if (hold && now > hold.until) hold = null;
      const t = live.telemetry;
      const phase = live.timing?.phase;

      if (timerEl) {
        if (hold) timerEl.textContent = formatTime(hold.time, 3, true);
        else if (phase === 'running') timerEl.textContent = formatTime(live.liveRunTime(now) ?? 0, 1, true);
        else if (phase === 'finished' && live.timing?.last?.time != null) timerEl.textContent = formatTime(live.timing.last.time, 3, true);
        else timerEl.textContent = phase === 'preStart' ? '0:00.0' : '—:——.—';
      }

      const d = hold ? hold.deltaPB : phase === 'running' ? t?.dPB : undefined;
      if (deltaEl && deltaBox) {
        if (d == null || Math.abs(d) < 0.005) {
          deltaEl.textContent = d == null ? '—' : '0.00';
          deltaBox.style.background = '#232838';
          deltaBox.style.color = d == null ? '#a3a7b2' : '#efefef';
        } else {
          deltaEl.textContent = formatDelta(d, Math.abs(d) < 10 ? 2 : 1);
          deltaBox.style.background = d <= 0 ? DELTA.faster : DELTA.slower;
          deltaBox.style.color = '#ffffff';
        }
      }
      if (leadEl) {
        const l = !hold && phase === 'running' ? t?.dLead : undefined;
        leadEl.textContent = l == null ? '—' : formatDelta(l, 2);
      }

      if (gearEl) gearEl.textContent = t ? gearLabel(t.gear) : 'N';
      if (speedEl) speedEl.textContent = t?.spd != null ? Math.round(t.spd).toString() : '0';

      const ratio = t?.rpm != null && t.rpmMax ? t.rpm / t.rpmMax : 0;
      const lit = Math.round(ratio * RPM_CELLS);
      const flash = ratio > 0.965 && Math.floor(now / 90) % 2 === 0;
      rpmCells.forEach((cell, i) => {
        if (!cell) return;
        let color = '#232838';
        if (flash) color = RPM.shift;
        else if (i < lit) color = i < RPM_CELLS * 0.6 ? RPM.low : i < RPM_CELLS * 0.85 ? RPM.mid : RPM.high;
        cell.style.background = color;
      });

      for (const k of ['clu', 'brk', 'thr'] as const) {
        const el = pedalFills[k];
        if (el) el.style.transform = `scaleY(${pct(t?.[k])})`;
      }
    });

    return () => {
      offEvent();
      offFrame();
      window.removeEventListener('resize', onResize);
    };
  });
</script>

<Stage width={W} height={H} safe>
  <div class="dash" style="--driver:{driver?.color ?? '#8e8e93'}">
    <div class="rpm">
      {#each Array(RPM_CELLS) as _, i (i)}
        <div class="cell" bind:this={rpmCells[i]}></div>
      {/each}
    </div>

    <section class="delta">
      <span class="label">vs your best</span>
      <div class="pill num" bind:this={deltaBox}><span bind:this={deltaEl}>—</span></div>
      <div class="lead">
        <span class="label">vs {leader?.code ?? 'leader'}</span>
        <span class="num" bind:this={leadEl}>—</span>
      </div>
    </section>

    <section class="center">
      <button class="who" onclick={() => (pickerOpen = true)} aria-label="Change driver">
        <span class="swatch"></span>
        <span class="name">{driver?.name ?? 'Tap to pick driver'}</span>
        <span class="chev">▾</span>
      </button>
      <div class="phase-row">
        <span class="phase label">{phaseLabel}</span>
        {#if timing && !timing.valid && timing.phase === 'running' && !hold}
          <span class="flag invalid">{invalidReasonText(timing.invalidReason)}</span>
        {/if}
        {#if kind === 'stage' && (timing?.resets ?? 0) > 0}
          <span class="flag resets">{timing?.resets} reset{timing?.resets === 1 ? '' : 's'}</span>
        {/if}
        {#if hold && hold.result !== 'invalid' && RESULT[hold.result].tag}
          <span class="flag" style="background:{RESULT[hold.result].fill};color:{RESULT[hold.result].ink}">{hold.result === 'sessionBest' ? 'FASTEST' : 'PB'}</span>
        {/if}
      </div>
      <span class="timer num" bind:this={timerEl}>—:——.—</span>
      <span class="position num">{positionLine}</span>
    </section>

    <section class="car">
      <span class="gear" bind:this={gearEl}>N</span>
      <span class="speed"><span class="num" bind:this={speedEl}>0</span> <span class="label">km/h</span></span>
    </section>

    <section class="segments" style="grid-template-columns:repeat({Math.max(1, segs.length)}, 1fr)">
      {#each segs as seg (seg.index)}
        {@const r = RESULT[seg.result]}
        {@const current = !hold && timing?.phase === 'running' && timing.currentSegment === seg.index}
        <div class="seg" class:current style={seg.time != null ? `background:${r.fill};color:${r.ink}` : ''}>
          <span class="seg-name">{segmentName(timing?.segmentLabel ?? 'S', seg.index)}{#if seg.time != null && r.tag}&nbsp;· {r.tag}{/if}</span>
          {#if seg.time != null}
            <span class="seg-time num">{formatTime(seg.time, 2)}</span>
          {:else}
            <span class="seg-time num pending">{seg.pb != null ? formatTime(seg.pb, 2) : ''}</span>
          {/if}
        </div>
      {/each}
    </section>

    <section class="pedals" aria-label="Pedals">
      {#each [{ k: 'clu', c: PEDAL.clutch, l: 'C' }, { k: 'brk', c: PEDAL.brake, l: 'B' }, { k: 'thr', c: PEDAL.throttle, l: 'T' }] as p (p.k)}
        <div class="pedal">
          <div class="track" style="background:{p.c}2e">
            <div class="fill" style="background:{p.c}" bind:this={pedalFills[p.k as 'clu' | 'brk' | 'thr']}></div>
          </div>
          <span class="label">{p.l}</span>
        </div>
      {/each}
    </section>

    <Toast />
    <DriverPicker bind:open={pickerOpen} />

    {#if !live.connected}
      <div class="offline"><span class="label">{live.everConnected ? 'Reconnecting…' : 'Connecting…'}</span></div>
    {/if}
  </div>
</Stage>

{#if portrait}
  <div class="rotate">Turn your phone sideways</div>
{/if}

<style>
  .dash {
    position: absolute;
    inset: 0;
    background: var(--page);
    user-select: none;
    -webkit-user-select: none;
  }
  .rpm {
    position: absolute;
    left: 0;
    right: 0;
    top: 0;
    height: 18px;
    display: flex;
    gap: 3px;
  }
  .cell {
    flex: 1;
    border-radius: 3px;
    background: #232838;
  }
  .delta {
    position: absolute;
    left: 0;
    top: 34px;
    width: 236px;
    display: flex;
    flex-direction: column;
    gap: 6px;
  }
  .delta > .label {
    font-size: 16px;
  }
  .pill {
    height: 104px;
    border-radius: 12px;
    display: grid;
    place-items: center;
    font-size: 60px;
    font-weight: 700;
    background: #232838;
    color: var(--ink-2);
  }
  .lead {
    display: flex;
    justify-content: space-between;
    align-items: baseline;
    font-size: 26px;
    font-weight: 600;
    padding: 4px 4px 0;
  }
  .lead .label {
    font-size: 15px;
  }
  .center {
    position: absolute;
    left: 252px;
    top: 30px;
    width: 352px;
    display: flex;
    flex-direction: column;
    align-items: flex-start;
  }
  .who {
    display: flex;
    align-items: center;
    gap: 10px;
    max-width: 100%;
    font: inherit;
    font-size: 24px;
    font-weight: 600;
    color: var(--ink);
    background: var(--panel);
    border: 0;
    border-radius: 8px;
    padding: 6px 12px 6px 8px;
  }
  .who .swatch {
    width: 8px;
    height: 26px;
    border-radius: 2px;
    background: var(--driver);
    flex: none;
  }
  .who .name {
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }
  .chev {
    color: var(--ink-2);
    font-size: 18px;
  }
  .phase-row {
    display: flex;
    gap: 8px;
    margin-top: 10px;
    min-height: 28px;
    align-items: center;
  }
  .phase {
    font-size: 18px;
    color: var(--ink);
  }
  .flag {
    font-family: var(--font-cond);
    font-weight: 700;
    font-size: 16px;
    letter-spacing: 0.08em;
    padding: 3px 9px;
    border-radius: 5px;
  }
  .flag.invalid {
    background: #4a4d57;
    color: #fff;
  }
  .flag.resets {
    background: #d29e00;
    color: #0b0b0b;
  }
  .timer {
    font-size: 80px;
    font-weight: 600;
    line-height: 1;
    margin-top: 4px;
    letter-spacing: -0.01em;
  }
  .position {
    margin-top: 8px;
    font-size: 22px;
    color: var(--ink-2);
  }
  .car {
    position: absolute;
    right: 0;
    top: 30px;
    width: 200px;
    height: 230px;
    border-radius: 12px;
    background: var(--panel);
    display: flex;
    flex-direction: column;
    align-items: center;
    justify-content: center;
  }
  .gear {
    font-size: 140px;
    font-weight: 700;
    line-height: 1;
  }
  .speed {
    font-size: 34px;
    font-weight: 600;
    margin-top: 2px;
  }
  .speed .label {
    font-size: 15px;
  }
  .segments {
    position: absolute;
    left: 0;
    bottom: 0;
    width: 700px;
    height: 112px;
    display: grid;
    gap: 3px;
    border-radius: 10px;
    overflow: hidden;
  }
  .seg {
    background: var(--panel-2);
    display: flex;
    flex-direction: column;
    justify-content: space-between;
    padding: 10px 12px;
  }
  .seg.current {
    box-shadow: inset 0 -5px 0 var(--driver);
  }
  .seg-name {
    font-family: var(--font-cond);
    font-weight: 700;
    font-size: 18px;
    letter-spacing: 0.08em;
  }
  .seg-time {
    font-size: 34px;
    font-weight: 600;
  }
  .seg-time.pending {
    color: var(--ink-3);
    font-size: 26px;
  }
  .pedals {
    position: absolute;
    right: 0;
    bottom: 0;
    width: 104px;
    height: 112px;
    display: flex;
    justify-content: space-between;
  }
  .pedal {
    width: 28px;
    display: flex;
    flex-direction: column;
    align-items: center;
    gap: 3px;
  }
  .pedal .track {
    position: relative;
    width: 24px;
    flex: 1;
    border-radius: 4px;
    overflow: hidden;
  }
  .pedal .fill {
    position: absolute;
    inset: 0;
    transform-origin: bottom;
    transform: scaleY(0);
  }
  .pedal .label {
    font-size: 14px;
  }
  .offline {
    position: absolute;
    left: 50%;
    top: 50%;
    transform: translate(-50%, -50%);
    padding: 16px 28px;
    border-radius: 10px;
    background: rgba(11, 13, 18, 0.92);
    border: 1px solid var(--line);
    z-index: 60;
  }
  .offline .label {
    font-size: 24px;
    color: var(--ink);
  }
  .rotate {
    position: fixed;
    left: 50%;
    bottom: max(16px, env(safe-area-inset-bottom));
    transform: translateX(-50%);
    padding: 10px 18px;
    border-radius: 10px;
    background: var(--panel-3);
    color: var(--ink);
    font-size: 16px;
    z-index: 100;
  }
</style>
