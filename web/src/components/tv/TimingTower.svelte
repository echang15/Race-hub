<script lang="ts">
  import { live } from '../../lib/live.svelte';
  import { formatDelta, formatTime } from '../../lib/format';
  import { RESULT } from '../../lib/theme';

  const rows = $derived(live.leaderboard?.rows ?? []);
  const kind = $derived(live.session?.kind ?? 'circuit');
  const activeId = $derived(live.drivers.activeDriverId);
  const visible = $derived(rows.slice(0, 10));
</script>

<section class="tower">
  <div class="head">
    <span class="label">Timing</span>
    <span class="label sub">Best {kind === 'stage' ? 'stage' : 'lap'}</span>
  </div>

  {#if visible.length === 0}
    <div class="empty">No drivers yet</div>
  {/if}

  <ol>
    {#each visible as row (row.driverId)}
      {@const d = live.driver(row.driverId)}
      {@const isLeader = row.pos === 1}
      <li class:active={row.driverId === activeId} class:notime={row.best == null}>
        <span class="pos num">{row.pos ?? '–'}</span>
        <span class="swatch" style="background:{d?.color ?? '#8e8e93'}"></span>
        <span class="code">{d?.code ?? '???'}</span>
        <span class="time num">
          {#if row.best == null}
            <span class="dim">NO TIME</span>
          {:else if isLeader}
            {formatTime(row.best)}
          {:else}
            {formatDelta(row.gap)}
          {/if}
        </span>
        <span class="segs" aria-hidden="true">
          {#each row.segments as s, i (i)}
            <i class:has={s.time != null} style={s.sb ? `background:${RESULT.sessionBest.fill}` : ''}></i>
          {/each}
        </span>
        {#if row.driverId === activeId}
          <span class="ontrack label">Driving</span>
        {:else}
          <span class="runs label num">{row.runs}</span>
        {/if}
      </li>
    {/each}
  </ol>

  <div class="legend">
    <span><i style="background:{RESULT.sessionBest.fill}"></i>Fastest {kind === 'stage' ? 'split' : 'sector'}</span>
    <span class="label">Runs</span>
  </div>
</section>

<style>
  .tower {
    position: absolute;
    left: 32px;
    top: 108px;
    width: 460px;
    height: 604px;
    background: var(--panel);
    border-radius: 10px;
    padding: 18px 18px 14px;
    display: flex;
    flex-direction: column;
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
    font-size: 22px;
  }
  ol {
    list-style: none;
    margin: 8px 0 0;
    padding: 0;
    flex: 1;
  }
  li {
    display: grid;
    grid-template-columns: 34px 8px 74px 1fr 64px 76px;
    align-items: center;
    column-gap: 12px;
    height: 48px;
    padding: 0 6px;
    border-radius: 6px;
    font-size: 26px;
  }
  li + li {
    margin-top: 4px;
  }
  li.active {
    background: var(--panel-3);
  }
  .pos {
    text-align: right;
    color: var(--ink-2);
    font-weight: 600;
  }
  .swatch {
    width: 8px;
    height: 30px;
    border-radius: 2px;
  }
  .code {
    font-family: var(--font-cond);
    font-weight: 700;
    letter-spacing: 0.06em;
    font-size: 28px;
  }
  .time {
    text-align: right;
    font-weight: 600;
  }
  .notime .time .dim {
    font-family: var(--font-cond);
    font-size: 18px;
    letter-spacing: 0.08em;
    color: var(--ink-3);
  }
  .segs {
    display: flex;
    gap: 3px;
    justify-content: flex-end;
  }
  .segs i {
    flex: 1;
    max-width: 18px;
    height: 8px;
    border-radius: 4px;
    background: var(--panel-3);
  }
  .segs i.has {
    background: #4a4f5e;
  }
  .ontrack {
    font-size: 15px;
    color: var(--ink);
    text-align: center;
    border-radius: 4px;
    padding: 3px 0;
    background: #2f3547;
  }
  .runs {
    text-align: center;
    font-size: 20px;
    color: var(--ink-3);
  }
  .legend {
    display: flex;
    justify-content: space-between;
    padding: 10px 6px 0;
    border-top: 1px solid var(--line);
    font-size: 16px;
    color: var(--ink-2);
  }
  .legend span {
    display: inline-flex;
    align-items: center;
    gap: 8px;
  }
  .legend i {
    width: 18px;
    height: 8px;
    border-radius: 4px;
  }
</style>
