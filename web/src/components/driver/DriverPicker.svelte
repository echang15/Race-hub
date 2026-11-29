<script lang="ts">
  import { live } from '../../lib/live.svelte';

  // "Who's driving?" — tap your name before you go out. Big targets for use on a mounted phone.
  let { open = $bindable(false) }: { open?: boolean } = $props();

  const runInProgress = $derived(live.timing?.phase === 'running');

  function pick(id: string) {
    live.send('setDriver', { driverId: id });
    open = false;
  }
</script>

{#if open}
  <div class="backdrop" role="presentation" onclick={() => (open = false)}>
    <div class="sheet" role="dialog" aria-label="Who's driving?" tabindex="-1" onclick={(e) => e.stopPropagation()} onkeydown={(e) => e.key === 'Escape' && (open = false)}>
      <div class="head">
        <span class="title">Who's driving?</span>
        <button class="close" onclick={() => (open = false)}>Close</button>
      </div>
      {#if runInProgress}
        <p class="warn">Changing driver now voids the {live.session?.kind === 'stage' ? 'stage' : 'lap'} in progress.</p>
      {/if}
      <div class="grid">
        {#each live.drivers.drivers as d (d.id)}
          <button class="driver" class:active={d.id === live.drivers.activeDriverId} onclick={() => pick(d.id)}>
            <span class="swatch" style="background:{d.color}"></span>
            <span class="name">{d.name}</span>
            <span class="code">{d.code}</span>
          </button>
        {/each}
      </div>
      {#if live.drivers.drivers.length === 0}
        <p class="warn">No drivers yet. Add them in SimHub → Race Hub.</p>
      {/if}
    </div>
  </div>
{/if}

<style>
  .backdrop {
    position: absolute;
    inset: 0;
    background: rgba(5, 6, 10, 0.78);
    z-index: 50;
    display: grid;
    place-items: center;
  }
  .sheet {
    width: 760px;
    max-height: 370px;
    overflow: auto;
    background: var(--panel);
    border-radius: 14px;
    padding: 18px 20px;
    border: 1px solid var(--line);
  }
  .head {
    display: flex;
    justify-content: space-between;
    align-items: center;
  }
  .title {
    font-size: 28px;
    font-weight: 600;
  }
  .close {
    font: inherit;
    font-size: 20px;
    color: var(--ink);
    background: var(--panel-3);
    border: 0;
    border-radius: 8px;
    padding: 8px 16px;
  }
  .warn {
    margin: 8px 0 0;
    color: #d29e00;
    font-size: 18px;
  }
  .grid {
    display: grid;
    grid-template-columns: 1fr 1fr;
    gap: 10px;
    margin-top: 14px;
  }
  .driver {
    display: flex;
    align-items: center;
    gap: 14px;
    height: 64px;
    padding: 0 16px;
    border-radius: 10px;
    border: 2px solid transparent;
    background: var(--panel-2);
    color: var(--ink);
    font: inherit;
    font-size: 24px;
    text-align: left;
  }
  .driver.active {
    border-color: var(--ink-2);
    background: var(--panel-3);
  }
  .swatch {
    width: 10px;
    height: 34px;
    border-radius: 3px;
    flex: none;
  }
  .name {
    flex: 1;
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }
  .code {
    font-family: var(--font-cond);
    font-weight: 700;
    letter-spacing: 0.06em;
    color: var(--ink-2);
  }
</style>
