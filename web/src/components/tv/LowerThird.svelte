<script lang="ts">
  import { onMount } from 'svelte';
  import { everyFrame, live } from '../../lib/live.svelte';
  import { formatDelta, formatTime, invalidReasonText, segmentName } from '../../lib/format';
  import { DELTA, RESULT } from '../../lib/theme';
  import type { SegmentResult } from '../../lib/types';

  const timing = $derived(live.timing);
  const kind = $derived(timing?.kind ?? live.session?.kind ?? 'circuit');
  const runDriver = $derived(live.driver(timing?.driverId) ?? live.activeDriver);
  const leader = $derived(live.driver(timing?.sessionBest?.driverId));

  // Hold the final time on screen for a few seconds after the line, broadcast-style.
  let hold = $state<{ time: number; result: SegmentResult; deltaPB?: number; until: number; valid: boolean } | null>(null);

  let timerEl: HTMLSpanElement;
  let dPbEl: HTMLSpanElement;
  let dLeadEl: HTMLSpanElement;
  let dPbBox: HTMLDivElement;
  let dLeadBox: HTMLDivElement;

  const phaseLabel = $derived.by(() => {
    const p = timing?.phase;
    if (hold) return kind === 'stage' ? 'Stage time' : `Lap ${timing?.last?.number ?? ''}`.trim();
    switch (p) {
      case 'running': return kind === 'stage' ? 'Stage' : `Lap ${timing?.runNumber ?? ''}`;
      case 'outLap': return timing?.inPit ? 'Pit lane' : 'Out lap';
      case 'preStart': return 'At the start';
      case 'finished': return 'Finished';
      default: return 'Waiting';
    }
  });

  onMount(() => {
    const offEvent = live.onEvent((e) => {
      if (e.name === 'runCompleted' && e.time != null) {
        hold = { time: e.time, result: e.result, deltaPB: e.deltaPB, until: performance.now() + 6000, valid: e.result !== 'invalid' };
      }
      if (e.name === 'driverChanged' || e.name === 'sessionReset' || e.name === 'trackChanged') hold = null;
    });

    const offFrame = everyFrame((now) => {
      if (hold && now > hold.until) hold = null;
      if (!timerEl) return;
      const phase = live.timing?.phase;
      if (hold) {
        timerEl.textContent = formatTime(hold.time, 3, true);
      } else if (phase === 'running') {
        timerEl.textContent = formatTime(live.liveRunTime(now) ?? 0, 1, true);
      } else if (phase === 'finished' && live.timing?.last?.time != null) {
        timerEl.textContent = formatTime(live.timing.last.time, 3, true);
      } else {
        timerEl.textContent = phase === 'preStart' ? '0:00.0' : '—:——.—';
      }

      const t = live.telemetry;
      const showLive = !hold && phase === 'running';
      setDelta(dPbBox, dPbEl, showLive ? t?.dPB : hold?.deltaPB);
      setDelta(dLeadBox, dLeadEl, showLive ? t?.dLead : undefined);
    });
    return () => {
      offEvent();
      offFrame();
    };
  });

  function setDelta(box: HTMLDivElement, el: HTMLSpanElement, value: number | undefined) {
    if (!box || !el) return;
    if (value == null || Math.abs(value) < 0.0005) {
      el.textContent = value == null ? '—' : '0.000';
      box.style.background = '#232838';
      box.style.color = value == null ? '#a3a7b2' : '#efefef';
      return;
    }
    el.textContent = formatDelta(value, Math.abs(value) < 10 ? 3 : 1);
    box.style.background = value <= 0 ? DELTA.faster : DELTA.slower;
    box.style.color = '#ffffff';
  }

  const holdResult = $derived(hold ? RESULT[hold.result] : null);

  // While holding the final time, keep showing that run's segments instead of the new lap's empty boxes.
  const displaySegs = $derived.by(() => {
    if (hold && timing?.last) {
      return timing.last.segments.map((s, i) => ({ index: i, time: s.time, result: s.result, pb: undefined as number | undefined }));
    }
    return (timing?.segments ?? []).map((s) => ({ index: s.index, time: s.time, result: s.result, pb: s.pb }));
  });
</script>

<section class="lower" style="--driver:{runDriver?.color ?? '#8e8e93'}">
  <div class="driver">
    <span class="bar"></span>
    <span class="name">{runDriver?.name ?? 'No driver'}</span>
    {#if runDriver}<span class="code">{runDriver.code}</span>{/if}
    <span class="spacer"></span>
    {#if timing && !timing.valid && timing.phase === 'running' && !hold}
      <span class="flag invalid">{invalidReasonText(timing.invalidReason)}</span>
    {/if}
    {#if kind === 'stage' && (timing?.resets ?? 0) > 0}
      <span class="flag resets">{timing?.resets} reset{timing?.resets === 1 ? '' : 's'}</span>
    {/if}
    <span class="phase label">{phaseLabel}</span>
  </div>

  <div class="clock">
    <span class="timer num" bind:this={timerEl}>—:——.—</span>
    {#if holdResult && hold}
      {#if !hold.valid}
        <span class="result" style="background:{holdResult.fill};color:{holdResult.ink}">{invalidReasonText(timing?.last?.invalidReason)}</span>
      {:else if holdResult.tag}
        <span class="result" style="background:{holdResult.fill};color:{holdResult.ink}">{hold.result === 'sessionBest' ? 'FASTEST' : 'PERSONAL BEST'}</span>
      {/if}
    {/if}
    <div class="deltas">
      <div class="delta">
        <span class="label">vs {runDriver?.code ?? 'own'} best</span>
        <div class="pill num" bind:this={dPbBox}><span bind:this={dPbEl}>—</span></div>
      </div>
      <div class="delta">
        <span class="label">vs leader{leader ? ` ${leader.code}` : ''}</span>
        <div class="pill num" bind:this={dLeadBox}><span bind:this={dLeadEl}>—</span></div>
      </div>
    </div>
  </div>

  <div class="segments" style="grid-template-columns:repeat({Math.max(1, timing?.segmentCount ?? 3)}, 1fr)">
    {#each displaySegs as seg (seg.index)}
      {@const r = RESULT[seg.result]}
      {@const current = !hold && timing?.phase === 'running' && timing.currentSegment === seg.index}
      <div class="seg" class:done={seg.time != null} class:current style={seg.time != null ? `background:${r.fill};color:${r.ink}` : ''}>
        <div class="seg-top">
          <span class="seg-name">{segmentName(timing?.segmentLabel ?? 'S', seg.index)}</span>
          {#if seg.time != null && r.tag}<span class="seg-tag">{r.tag}</span>{/if}
        </div>
        {#if seg.time != null}
          <span class="seg-time num">{formatTime(seg.time, 3)}</span>
          <span class="seg-delta num">{seg.pb != null && seg.result !== 'invalid' ? formatDelta(seg.time - seg.pb) : ''}</span>
        {:else}
          <span class="seg-time num pending">{seg.pb != null ? formatTime(seg.pb, 3) : '—'}</span>
          <span class="seg-delta pending">{seg.pb != null ? 'personal best' : ''}</span>
        {/if}
      </div>
    {/each}
  </div>
</section>

<style>
  .lower {
    position: absolute;
    left: 32px;
    top: 732px;
    width: 1116px;
    height: 316px;
    background: var(--panel);
    border-radius: 10px;
    overflow: hidden;
    padding: 0 24px 20px;
    display: flex;
    flex-direction: column;
  }
  .driver {
    display: flex;
    align-items: center;
    gap: 16px;
    height: 72px;
    margin: 0 -24px;
    padding: 0 24px;
    background: linear-gradient(90deg, color-mix(in srgb, var(--driver) 22%, var(--panel)) 0%, var(--panel) 70%);
  }
  .bar {
    width: 10px;
    height: 40px;
    border-radius: 3px;
    background: var(--driver);
  }
  .name {
    font-size: 38px;
    font-weight: 600;
    white-space: nowrap;
  }
  .code {
    font-family: var(--font-cond);
    font-weight: 700;
    font-size: 24px;
    letter-spacing: 0.08em;
    padding: 2px 10px;
    border-radius: 5px;
    background: rgba(255, 255, 255, 0.08);
    color: var(--ink-2);
  }
  .spacer {
    flex: 1;
  }
  .phase {
    font-size: 24px;
    color: var(--ink);
    padding: 4px 14px;
    border-radius: 6px;
    background: rgba(255, 255, 255, 0.08);
  }
  .flag {
    font-family: var(--font-cond);
    font-weight: 700;
    font-size: 20px;
    letter-spacing: 0.08em;
    padding: 4px 12px;
    border-radius: 6px;
  }
  .flag.invalid {
    background: #4a4d57;
    color: #fff;
  }
  .flag.resets {
    background: #d29e00;
    color: #0b0b0b;
  }
  .clock {
    display: flex;
    align-items: center;
    gap: 24px;
    height: 128px;
  }
  .timer {
    font-size: 104px;
    font-weight: 600;
    letter-spacing: -0.01em;
    line-height: 1;
    min-width: 400px;
  }
  .result {
    font-family: var(--font-cond);
    font-weight: 700;
    font-size: 24px;
    letter-spacing: 0.08em;
    padding: 6px 14px;
    border-radius: 6px;
    white-space: nowrap;
  }
  .deltas {
    margin-left: auto;
    display: flex;
    gap: 18px;
  }
  .delta {
    display: flex;
    flex-direction: column;
    align-items: flex-end;
    gap: 6px;
  }
  .delta .label {
    font-size: 17px;
  }
  .pill {
    min-width: 168px;
    text-align: center;
    font-size: 40px;
    font-weight: 600;
    padding: 4px 16px;
    border-radius: 8px;
    background: #232838;
    color: var(--ink-2);
  }
  .segments {
    display: grid;
    gap: 2px;
    flex: 1;
    border-radius: 8px;
    overflow: hidden;
  }
  .seg {
    background: var(--panel-2);
    padding: 10px 16px;
    display: flex;
    flex-direction: column;
    justify-content: space-between;
    position: relative;
  }
  .seg.current {
    box-shadow: inset 0 -4px 0 var(--driver);
  }
  .seg-top {
    display: flex;
    justify-content: space-between;
    align-items: center;
  }
  .seg-name {
    font-family: var(--font-cond);
    font-weight: 700;
    font-size: 20px;
    letter-spacing: 0.08em;
    opacity: 0.85;
  }
  .seg-tag {
    font-family: var(--font-cond);
    font-weight: 700;
    font-size: 16px;
    letter-spacing: 0.08em;
    padding: 1px 7px;
    border-radius: 4px;
    background: rgba(0, 0, 0, 0.22);
  }
  .seg-time {
    font-size: 32px;
    font-weight: 600;
  }
  .seg-delta {
    font-size: 19px;
    opacity: 0.9;
    min-height: 23px;
  }
  .pending {
    color: var(--ink-3);
  }
</style>
