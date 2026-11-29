<script lang="ts">
  import { onMount } from 'svelte';
  import Qr from '../components/Qr.svelte';
  import { live } from '../lib/live.svelte';

  // Setup page: links and QR codes for each screen. Open it on the sim PC and scan with the phone.

  onMount(() => {
    live.connect(5);
    document.title = 'Race Hub';
  });

  const isLocal = ['localhost', '127.0.0.1', '::1', '[::1]'].includes(location.hostname);
  // On the PC itself "localhost" works, but the phone and TV need the PC's network address.
  const base = $derived(!isLocal ? location.origin : (live.server?.urls?.[0] ?? location.origin));
  const otherUrls = $derived((live.server?.urls ?? []).filter((u) => u !== base));

  const screens = $derived([
    { path: '/driver', title: 'Driver display', where: 'iPhone mounted on the rig', qr: true, ready: true },
    { path: '/tv', title: 'TV broadcast', where: 'Laptop connected to the TV', qr: true, ready: true },
    { path: '/control', title: 'Race control', where: "Friends' phones", qr: false, ready: false },
  ]);
</script>

<main>
  <header>
    <h1><span class="mark"></span>RACE HUB</h1>
    <span class="status" class:on={live.connected}>
      {live.connected ? `Connected · ${live.server?.source ?? ''} ${live.server?.version ?? ''}` : 'Connecting…'}
    </span>
  </header>

  {#if isLocal && !live.server}
    <p class="note">Waiting for the server to report this PC's network address…</p>
  {/if}

  <div class="cards">
    {#each screens as s (s.path)}
      <section class="card" class:soon={!s.ready}>
        <div class="text">
          <h2>{s.title}</h2>
          <p class="where">{s.where}</p>
          {#if s.ready}
            <p class="url">{base}{s.path}</p>
            <a class="open" href={s.path}>Open here</a>
          {:else}
            <p class="where">Coming in phase 4</p>
          {/if}
        </div>
        {#if s.qr && s.ready}
          <div class="qr"><Qr text={base + s.path} size={168} /></div>
        {/if}
      </section>
    {/each}
  </div>

  <section class="tips">
    <h2>Phone tips</h2>
    <ol>
      <li>Scan the Driver QR code with the iPhone camera and open it in Safari.</li>
      <li>Tap <b>Share</b> → <b>Add to Home Screen</b>, then open Race Hub from the new icon (full screen, no browser bars).</li>
      <li>While racing: Settings → Display &amp; Brightness → Auto-Lock → <b>Never</b>, and keep the phone charging.</li>
      <li>Tap your name on the driver display to change who's driving.</li>
    </ol>
    {#if otherUrls.length > 0}
      <p class="note">Other addresses for this PC: {otherUrls.join(' · ')}</p>
    {/if}
    <p class="note">Full guide: docs/SETUP.md in the Race Hub repository.</p>
  </section>
</main>

<style>
  main {
    height: 100%;
    overflow: auto;
    padding: max(28px, env(safe-area-inset-top)) max(20px, env(safe-area-inset-right)) 40px max(20px, env(safe-area-inset-left));
    max-width: 1100px;
    margin: 0 auto;
  }
  header {
    display: flex;
    align-items: center;
    justify-content: space-between;
    flex-wrap: wrap;
    gap: 12px;
  }
  h1 {
    display: flex;
    align-items: center;
    gap: 14px;
    font-family: var(--font-cond);
    letter-spacing: 0.12em;
    font-size: 38px;
    margin: 0;
  }
  .mark {
    width: 10px;
    height: 34px;
    border-radius: 3px;
    background: linear-gradient(180deg, #9061f9, #338ced);
  }
  .status {
    font-size: 16px;
    color: var(--ink-2);
    padding: 6px 12px;
    border-radius: 8px;
    background: var(--panel);
  }
  .status.on::before {
    content: '';
    display: inline-block;
    width: 9px;
    height: 9px;
    border-radius: 50%;
    background: #1db865;
    margin-right: 8px;
  }
  .cards {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(min(100%, 440px), 1fr));
    gap: 16px;
    margin-top: 24px;
  }
  .card {
    display: flex;
    justify-content: space-between;
    gap: 16px;
    padding: 20px;
    border-radius: 12px;
    background: var(--panel);
  }
  .card.soon {
    opacity: 0.6;
  }
  h2 {
    margin: 0;
    font-size: 22px;
    font-weight: 600;
  }
  .where {
    margin: 6px 0 0;
    color: var(--ink-2);
    font-size: 16px;
  }
  .text {
    min-width: 0;
  }
  .url {
    margin: 14px 0 0;
    font-size: 17px;
    overflow-wrap: anywhere;
    font-variant-numeric: tabular-nums;
  }
  .open {
    display: inline-block;
    margin-top: 14px;
    padding: 8px 14px;
    border-radius: 8px;
    background: var(--panel-3);
    color: var(--ink);
    text-decoration: none;
    font-size: 16px;
  }
  .qr {
    flex: none;
  }
  .tips {
    margin-top: 24px;
    padding: 20px;
    border-radius: 12px;
    background: var(--panel);
  }
  .tips ol {
    margin: 12px 0 0;
    padding-left: 22px;
    line-height: 1.6;
    font-size: 17px;
  }
  .note {
    color: var(--ink-3);
    font-size: 15px;
    margin: 12px 0 0;
  }
</style>
