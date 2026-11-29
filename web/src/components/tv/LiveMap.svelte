<script lang="ts">
  import { onMount } from 'svelte';
  import { everyFrame, live } from '../../lib/live.svelte';

  // Builds the track outline from live world coordinates, binned by track progress so repeated laps
  // refine the same line instead of piling up. Phase 3 replaces this data source with a recorded,
  // saved map; the drawing stays the same.

  let { x = 512, y = 108, width = 916, height = 604 }: { x?: number; y?: number; width?: number; height?: number } = $props();

  let canvas: HTMLCanvasElement;
  let bins: (null | { x: number; z: number })[] = [];
  let filled = 0;
  let comboKey = '';
  let coverage = $state(0);
  const isStage = $derived(live.session?.kind === 'stage');

  function resetBins() {
    const len = live.session?.trackLengthM ?? 4000;
    const n = Math.max(300, Math.min(3000, Math.round(len / 4)));
    bins = new Array(n).fill(null);
    filled = 0;
    coverage = 0;
  }

  onMount(() => {
    resetBins();
    const offTelemetry = live.onTelemetry((t) => {
      const key = live.session?.comboKey ?? '';
      if (key !== comboKey) {
        comboKey = key;
        resetBins();
      }
      if (t.pct == null || t.x == null || t.z == null) return;
      if ((t.spd ?? 0) < 5) return; // ignore teleports/standing in the pits
      const i = Math.min(bins.length - 1, Math.max(0, Math.floor(t.pct * bins.length)));
      if (bins[i] == null) {
        filled++;
        coverage = filled / bins.length;
      }
      bins[i] = { x: t.x, z: t.z };
    });

    const offFrame = everyFrame(draw);
    return () => {
      offTelemetry();
      offFrame();
    };
  });

  function draw() {
    if (!canvas) return;
    const rect = canvas.getBoundingClientRect();
    const dpr = window.devicePixelRatio || 1;
    const pw = Math.max(1, Math.round(rect.width * dpr));
    const ph = Math.max(1, Math.round(rect.height * dpr));
    if (canvas.width !== pw || canvas.height !== ph) {
      canvas.width = pw;
      canvas.height = ph;
    }
    const ctx = canvas.getContext('2d')!;
    ctx.setTransform(pw / width, 0, 0, ph / height, 0, 0);
    ctx.clearRect(0, 0, width, height);

    const pts = bins.filter((b): b is { x: number; z: number } => b != null);
    if (pts.length < 2) return;

    let minX = Infinity, maxX = -Infinity, minZ = Infinity, maxZ = -Infinity;
    for (const p of pts) {
      if (p.x < minX) minX = p.x;
      if (p.x > maxX) maxX = p.x;
      if (p.z < minZ) minZ = p.z;
      if (p.z > maxZ) maxZ = p.z;
    }
    const pad = 70;
    const sx = (width - pad * 2) / Math.max(1, maxX - minX);
    const sz = (height - pad * 2 - 30) / Math.max(1, maxZ - minZ);
    const s = Math.min(sx, sz);
    const ox = (width - (maxX - minX) * s) / 2;
    const oz = (height + 30 - (maxZ - minZ) * s) / 2;
    // World Z grows "up" in most sims; flip so the map isn't mirrored.
    const X = (v: number) => ox + (v - minX) * s;
    const Y = (v: number) => height - (oz + (v - minZ) * s);

    const closed = !isStage && coverage > 0.97;
    const path = new Path2D();
    let started = false;
    let lastIdx = -10;
    bins.forEach((b, i) => {
      if (!b) return;
      if (!started || i - lastIdx > 6) {
        path.moveTo(X(b.x), Y(b.z));
        started = true;
      } else path.lineTo(X(b.x), Y(b.z));
      lastIdx = i;
    });
    if (closed) path.closePath();

    ctx.lineJoin = 'round';
    ctx.lineCap = 'round';
    ctx.strokeStyle = '#0b0d12';
    ctx.lineWidth = 16;
    ctx.stroke(path);
    ctx.strokeStyle = '#3a4052';
    ctx.lineWidth = 9;
    ctx.stroke(path);
    ctx.strokeStyle = '#7d8496';
    ctx.lineWidth = 2;
    ctx.stroke(path);

    // Start / finish: the first filled bin.
    const first = bins.find((b) => b != null);
    if (first && coverage > 0.97) {
      ctx.fillStyle = '#efefef';
      ctx.beginPath();
      ctx.arc(X(first.x), Y(first.z), 6, 0, Math.PI * 2);
      ctx.fill();
    }

    // Car marker.
    const t = live.telemetry;
    if (t?.x != null && t.z != null) {
      const d = live.activeDriver;
      const cx = X(t.x), cy = Y(t.z);
      ctx.beginPath();
      ctx.arc(cx, cy, 13, 0, Math.PI * 2);
      ctx.fillStyle = '#151821';
      ctx.fill();
      ctx.beginPath();
      ctx.arc(cx, cy, 10, 0, Math.PI * 2);
      ctx.fillStyle = d?.color ?? '#efefef';
      ctx.fill();
      if (d) {
        ctx.font = '700 24px "Barlow Condensed", sans-serif';
        const label = d.code;
        const w = ctx.measureText(label).width + 16;
        ctx.fillStyle = 'rgba(11,13,18,0.85)';
        ctx.beginPath();
        ctx.roundRect(cx + 18, cy - 16, w, 32, 6);
        ctx.fill();
        ctx.fillStyle = '#efefef';
        ctx.fillText(label, cx + 26, cy + 8);
      }
    }
  }
</script>

<section class="map" style="left:{x}px;top:{y}px;width:{width}px;height:{height}px">
  <div class="head">
    <span class="label">{isStage ? 'Stage map' : 'Track map'}</span>
    {#if coverage < 0.97}
      <span class="label building">Building from live data · {Math.round(coverage * 100)}%</span>
    {/if}
  </div>
  <canvas bind:this={canvas}></canvas>
</section>

<style>
  .map {
    position: absolute;
    background: var(--panel);
    border-radius: 10px;
    overflow: hidden;
  }
  .head {
    position: absolute;
    left: 24px;
    right: 24px;
    top: 18px;
    display: flex;
    justify-content: space-between;
    z-index: 1;
  }
  .head .label {
    font-size: 22px;
    color: var(--ink);
  }
  .head .building {
    font-size: 17px;
    color: var(--ink-3);
  }
  canvas {
    position: absolute;
    inset: 0;
    width: 100%;
    height: 100%;
  }
</style>
