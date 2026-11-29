<script lang="ts">
  import { live } from '../../lib/live.svelte';
  import { formatDelta, formatTime, invalidReasonText } from '../../lib/format';
  import { RESULT } from '../../lib/theme';

  const runs = $derived(live.history.runs.slice(0, 9));
  const best = $derived(live.timing?.sessionBest?.time);
  // Tag only the runs that hold a record right now: the session best and each driver's best.
  const sessionBestRun = $derived(live.timing?.sessionBest?.runNumber);
  const driverBestRuns = $derived(new Set((live.leaderboard?.rows ?? []).map((r) => r.bestRunNumber).filter((n) => n != null)));

  function tagFor(runNumber: number, valid: boolean): 'sessionBest' | 'personalBest' | null {
    if (!valid) return null;
    if (runNumber === sessionBestRun) return 'sessionBest';
    if (driverBestRuns.has(runNumber)) return 'personalBest';
    return null;
  }
  const kind = $derived(live.session?.kind ?? 'circuit');
</script>

<section class="history">
  <div class="head">
    <span class="label">Recent {kind === 'stage' ? 'stages' : 'laps'}</span>
    <span class="label sub">Gap to best</span>
  </div>
  {#if runs.length === 0}
    <div class="empty">Times appear here after the first {kind === 'stage' ? 'stage' : 'lap'}</div>
  {/if}
  <ul>
    {#each runs as run (run.driverId + run.number)}
      {@const d = live.driver(run.driverId)}
      {@const tag = tagFor(run.number, run.valid)}
      {@const r = RESULT[run.valid ? (tag ?? 'none') : 'invalid']}
      <li class:invalid={!run.valid}>
        <span class="swatch" style="background:{d?.color ?? '#8e8e93'}"></span>
        <span class="code">{d?.code ?? '???'}</span>
        <span class="time num">{formatTime(run.time)}</span>
        {#if !run.valid}
          <span class="chip" style="background:{r.fill};color:{r.ink}">{invalidReasonText(run.invalidReason)}</span>
        {:else if tag}
          <span class="chip" style="background:{r.fill};color:{r.ink}">{r.tag}</span>
        {:else}
          <span class="gap num">{best != null && run.time != null ? formatDelta(run.time - best) : ''}</span>
        {/if}
      </li>
    {/each}
  </ul>
</section>

<style>
  .history {
    position: absolute;
    left: 1448px;
    top: 108px;
    width: 440px;
    height: 604px;
    background: var(--panel);
    border-radius: 10px;
    padding: 18px 18px 14px;
  }
  .head {
    display: flex;
    justify-content: space-between;
    align-items: baseline;
    padding: 0 6px 12px;
    border-bottom: 1px solid var(--line);
  }
  .head .label {
    font-size: 22px;
    color: var(--ink);
  }
  .head .sub {
    font-size: 17px;
    color: var(--ink-2);
  }
  .empty {
    color: var(--ink-3);
    padding: 20px 6px;
    font-size: 20px;
    line-height: 1.35;
  }
  ul {
    list-style: none;
    margin: 8px 0 0;
    padding: 0;
  }
  li {
    display: grid;
    grid-template-columns: 8px 64px 1fr 118px;
    align-items: center;
    column-gap: 12px;
    height: 56px;
    padding: 0 6px;
    font-size: 26px;
    border-bottom: 1px solid #1d212c;
  }
  .swatch {
    width: 8px;
    height: 28px;
    border-radius: 2px;
  }
  .code {
    font-family: var(--font-cond);
    font-weight: 700;
    letter-spacing: 0.06em;
  }
  .time {
    font-weight: 600;
  }
  .invalid .time {
    color: var(--ink-3);
    text-decoration: line-through;
    text-decoration-thickness: 2px;
  }
  .chip {
    justify-self: end;
    font-family: var(--font-cond);
    font-weight: 700;
    font-size: 16px;
    letter-spacing: 0.08em;
    padding: 4px 9px;
    border-radius: 5px;
    white-space: nowrap;
  }
  .gap {
    justify-self: end;
    font-size: 22px;
    color: var(--ink-2);
  }
</style>
