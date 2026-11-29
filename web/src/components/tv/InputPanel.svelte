<script lang="ts">
  import { onMount } from 'svelte';
  import { everyFrame, live } from '../../lib/live.svelte';
  import { gearLabel, pct } from '../../lib/format';
  import { PEDAL, RPM } from '../../lib/theme';

  // Inputs panel: scrolling pedal trace (last 10 s), three matching pedal gauges, gear/speed/RPM.
  // Everything here updates from animation frames, not reactive state, to keep 60 Hz cheap.

  const TRACE_W = 420;
  const TRACE_H = 196;
  const WINDOW_S = 10;
  const RPM_SEGMENTS = 18;

  let traceCanvas: HTMLCanvasElement;
  let fills: Record<'clu' | 'brk' | 'thr', HTMLDivElement> = {} as never;
  let values: Record<'clu' | 'brk' | 'thr', HTMLSpanElement> = {} as never;
  let gearEl: HTMLSpanElement;
  let speedEl: HTMLSpanElement;
  let rpmEl: HTMLSpanElement;
  let steerEl: HTMLDivElement;
  let rpmCells: HTMLDivElement[] = [];

  const gauges = [
    { key: 'clu' as const, label: 'Clutch', short: 'CLU', color: PEDAL.clutch },
    { key: 'brk' as const, label: 'Brake', short: 'BRK', color: PEDAL.brake },
    { key: 'thr' as const, label: 'Throttle', short: 'THR', color: PEDAL.throttle },
  ];

  onMount(() => everyFrame(frame));

  function frame(now: number) {
    const t = live.telemetry;
    for (const g of gauges) {
      const v = pct(t?.[g.key]);
      if (fills[g.key]) fills[g.key].style.transform = `scaleY(${v})`;
      if (values[g.key]) values[g.key].textContent = `${Math.round(v * 100)}`;
    }
    if (gearEl) gearEl.textContent = t ? gearLabel(t.gear) : 'N';
    if (speedEl) speedEl.textContent = t?.spd != null ? Math.round(t.spd).toString() : '0';
    if (rpmEl) rpmEl.textContent = t?.rpm != null ? Math.round(t.rpm).toLocaleString('en-US') : '0';
    if (steerEl) {
      const s = Math.max(-1, Math.min(1, t?.steer ?? 0));
      steerEl.style.transform = `translateX(${s * 46}px)`;
    }

    const ratio = t?.rpm != null && t.rpmMax ? t.rpm / t.rpmMax : 0;
    const lit = Math.round(ratio * RPM_SEGMENTS);
    const flash = ratio > 0.965 && Math.floor(now / 90) % 2 === 0;
    rpmCells.forEach((cell, i) => {
      if (!cell) return;
      let color = 'var(--panel-3)';
      if (flash) color = RPM.shift;
      else if (i < lit) color = i < RPM_SEGMENTS * 0.6 ? RPM.low : i < RPM_SEGMENTS * 0.85 ? RPM.mid : RPM.high;
      cell.style.background = color;
    });

    drawTrace(now);
  }

  function drawTrace(now: number) {
    if (!traceCanvas) return;
    const rect = traceCanvas.getBoundingClientRect();
    const dpr = window.devicePixelRatio || 1;
    const pw = Math.max(1, Math.round(rect.width * dpr));
    const ph = Math.max(1, Math.round(rect.height * dpr));
    if (traceCanvas.width !== pw || traceCanvas.height !== ph) {
      traceCanvas.width = pw;
      traceCanvas.height = ph;
    }
    const ctx = traceCanvas.getContext('2d')!;
    ctx.setTransform(pw / TRACE_W, 0, 0, ph / TRACE_H, 0, 0);
    ctx.clearRect(0, 0, TRACE_W, TRACE_H);

    // Recessive hairline grid at 0 / 50 / 100 %.
    ctx.strokeStyle = '#262b38';
    ctx.lineWidth = 1;
    for (const f of [0, 0.5, 1]) {
      const y = 4 + (1 - f) * (TRACE_H - 8);
      ctx.beginPath();
      ctx.moveTo(0, Math.round(y) + 0.5);
      ctx.lineTo(TRACE_W, Math.round(y) + 0.5);
      ctx.stroke();
    }

    const samples = live.trace;
    if (samples.length < 2) return;
    const tNow = now / 1000;
    const x = (t: number) => TRACE_W - ((tNow - t) / WINDOW_S) * TRACE_W;
    const y = (v: number) => 4 + (1 - Math.max(0, Math.min(1, v))) * (TRACE_H - 8);

    const series: { key: 'thr' | 'brk' | 'clu'; color: string; area: boolean }[] = [
      { key: 'thr', color: PEDAL.throttle, area: true },
      { key: 'clu', color: PEDAL.clutch, area: false },
      { key: 'brk', color: PEDAL.brake, area: false },
    ];
    for (const s of series) {
      ctx.beginPath();
      let first = true;
      for (const p of samples) {
        const px = x(p.t);
        if (px < -4) continue;
        if (first) {
          ctx.moveTo(px, y(p[s.key]));
          first = false;
        } else ctx.lineTo(px, y(p[s.key]));
      }
      if (s.area) {
        const path = new Path2D();
        let started = false;
        let lastX = 0;
        for (const p of samples) {
          const px = x(p.t);
          if (px < -4) continue;
          if (!started) {
            path.moveTo(px, y(0));
            started = true;
          }
          path.lineTo(px, y(p[s.key]));
          lastX = px;
        }
        path.lineTo(lastX, y(0));
        path.closePath();
        ctx.fillStyle = s.color + '1a'; // ~10% wash
        ctx.fill(path);
      }
      ctx.strokeStyle = s.color;
      ctx.lineWidth = 2;
      ctx.lineJoin = 'round';
      ctx.lineCap = 'round';
      ctx.stroke();
    }
  }
</script>

<section class="inputs">
  <div class="head">
    <span class="label">Inputs</span>
    <span class="legend">
      {#each gauges as g (g.key)}
        <span><i style="background:{g.color}"></i>{g.label}</span>
      {/each}
    </span>
  </div>

  <div class="row">
    <div class="trace">
      <canvas bind:this={traceCanvas}></canvas>
      <span class="axis top label">100%</span>
      <span class="axis bottom label">−{WINDOW_S}s</span>
    </div>

    <div class="gauges">
      {#each gauges as g (g.key)}
        <div class="gauge">
          <span class="g-label label">{g.short}</span>
          <div class="track" style="background:{g.color}2e">
            <div class="fill" style="background:{g.color}" bind:this={fills[g.key]}></div>
          </div>
          <span class="g-value num" bind:this={values[g.key]}>0</span>
        </div>
      {/each}
    </div>
  </div>

  <div class="car">
    <div class="gear"><span bind:this={gearEl}>N</span></div>
    <div class="speed">
      <span class="v" bind:this={speedEl}>0</span>
      <span class="label">km/h</span>
    </div>
    <div class="rpm">
      <div class="cells">
        {#each Array(RPM_SEGMENTS) as _, i (i)}
          <div class="cell" bind:this={rpmCells[i]}></div>
        {/each}
      </div>
      <div class="rpm-text"><span class="num" bind:this={rpmEl}>0</span> <span class="label">rpm</span></div>
    </div>
    <div class="steer" title="Steering">
      <div class="steer-track"></div>
      <div class="steer-dot" bind:this={steerEl}></div>
    </div>
  </div>
</section>

<style>
  .inputs {
    position: absolute;
    left: 1168px;
    top: 732px;
    width: 720px;
    height: 316px;
    background: var(--panel);
    border-radius: 10px;
    padding: 16px 22px 18px;
    display: flex;
    flex-direction: column;
  }
  .head {
    display: flex;
    justify-content: space-between;
    align-items: baseline;
  }
  .head .label {
    font-size: 22px;
    color: var(--ink);
  }
  .legend {
    display: flex;
    gap: 16px;
    font-size: 17px;
    color: var(--ink-2);
  }
  .legend span {
    display: inline-flex;
    align-items: center;
    gap: 7px;
  }
  .legend i {
    width: 16px;
    height: 3px;
    border-radius: 2px;
  }
  .row {
    display: flex;
    gap: 26px;
    margin-top: 10px;
    height: 182px;
  }
  .trace {
    position: relative;
    width: 420px;
    height: 182px;
  }
  .trace canvas {
    width: 100%;
    height: 100%;
    display: block;
  }
  .axis {
    position: absolute;
    left: 0;
    font-size: 13px;
    color: var(--ink-3);
  }
  .axis.top {
    top: -17px;
    left: auto;
    right: 0;
  }
  .axis.bottom {
    bottom: -18px;
  }
  .gauges {
    flex: 1;
    display: flex;
    justify-content: space-around;
  }
  .gauge {
    display: flex;
    flex-direction: column;
    align-items: center;
    gap: 6px;
    width: 60px;
  }
  .g-label {
    font-size: 16px;
  }
  .track {
    position: relative;
    width: 28px;
    flex: 1;
    border-radius: 4px;
    overflow: hidden;
  }
  .fill {
    position: absolute;
    inset: 0;
    transform-origin: bottom;
    transform: scaleY(0);
    border-radius: 4px 4px 0 0;
  }
  .g-value {
    font-size: 24px;
    font-weight: 600;
    min-width: 48px;
    text-align: center;
  }
  .car {
    display: flex;
    align-items: center;
    gap: 18px;
    margin-top: 22px;
    height: 64px;
  }
  .gear {
    width: 64px;
    height: 64px;
    border-radius: 8px;
    background: var(--panel-3);
    display: grid;
    place-items: center;
    font-size: 46px;
    font-weight: 700;
  }
  .speed {
    display: flex;
    flex-direction: column;
    line-height: 1;
    width: 92px;
  }
  .speed .v {
    font-size: 44px;
    font-weight: 600;
  }
  .speed .label {
    font-size: 15px;
    margin-top: 4px;
  }
  .rpm {
    flex: 1;
    display: flex;
    flex-direction: column;
    gap: 6px;
  }
  .cells {
    display: flex;
    gap: 2px;
    height: 24px;
  }
  .cell {
    flex: 1;
    border-radius: 3px;
    background: var(--panel-3);
  }
  .rpm-text {
    font-size: 18px;
    color: var(--ink-2);
  }
  .rpm-text .label {
    font-size: 14px;
  }
  .steer {
    position: relative;
    width: 110px;
    height: 24px;
  }
  .steer-track {
    position: absolute;
    left: 6px;
    right: 6px;
    top: 10px;
    height: 4px;
    border-radius: 2px;
    background: var(--panel-3);
  }
  .steer-dot {
    position: absolute;
    left: 47px;
    top: 4px;
    width: 16px;
    height: 16px;
    border-radius: 50%;
    background: var(--ink);
    box-shadow: 0 0 0 2px var(--panel);
  }
</style>
