<script lang="ts">
  const views = [
    { href: '/tv', title: 'TV broadcast', text: 'Full broadcast layout for the big screen (open this on the TV laptop).', ready: true },
    { href: '/driver', title: 'Driver display', text: 'Landscape dash for the iPhone mounted on the rig.', ready: false, phase: 2 },
    { href: '/control', title: 'Race control', text: 'Pick who drives next, manage the queue and test lights.', ready: false, phase: 4 },
  ];
</script>

<main>
  <h1><span class="mark"></span>RACE HUB</h1>
  <p class="sub">Choose a screen</p>
  <div class="cards">
    {#each views as v (v.href)}
      <a class="card" class:soon={!v.ready} href={v.href}>
        <span class="title">{v.title}</span>
        <span class="text">{v.text}</span>
        {#if !v.ready}<span class="badge">Coming in phase {v.phase}</span>{/if}
      </a>
    {/each}
  </div>
</main>

<style>
  main {
    height: 100%;
    overflow: auto;
    padding: max(40px, env(safe-area-inset-top)) max(24px, env(safe-area-inset-right)) 40px max(24px, env(safe-area-inset-left));
    max-width: 980px;
    margin: 0 auto;
  }
  h1 {
    display: flex;
    align-items: center;
    gap: 14px;
    font-family: var(--font-cond);
    letter-spacing: 0.12em;
    font-size: 40px;
    margin: 0;
  }
  .mark {
    width: 10px;
    height: 36px;
    border-radius: 3px;
    background: linear-gradient(180deg, #9061f9, #338ced);
  }
  .sub {
    color: var(--ink-2);
    font-size: 20px;
    margin: 8px 0 28px;
  }
  .cards {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(260px, 1fr));
    gap: 16px;
  }
  .card {
    display: flex;
    flex-direction: column;
    gap: 10px;
    padding: 22px;
    border-radius: 12px;
    background: var(--panel);
    color: var(--ink);
    text-decoration: none;
    border: 1px solid transparent;
  }
  .card:hover {
    border-color: var(--line);
  }
  .card.soon {
    opacity: 0.7;
  }
  .title {
    font-size: 24px;
    font-weight: 600;
  }
  .text {
    color: var(--ink-2);
    font-size: 17px;
    line-height: 1.4;
  }
  .badge {
    align-self: flex-start;
    font-family: var(--font-cond);
    font-weight: 600;
    letter-spacing: 0.08em;
    text-transform: uppercase;
    font-size: 14px;
    padding: 3px 9px;
    border-radius: 5px;
    background: var(--panel-3);
    color: var(--ink-2);
  }
</style>
