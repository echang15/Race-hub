<script lang="ts">
  import { onMount } from 'svelte';
  import Stage from '../components/Stage.svelte';
  import TopBar from '../components/tv/TopBar.svelte';
  import TimingTower from '../components/tv/TimingTower.svelte';
  import LiveMap from '../components/tv/LiveMap.svelte';
  import RunHistory from '../components/tv/RunHistory.svelte';
  import LowerThird from '../components/tv/LowerThird.svelte';
  import InputPanel from '../components/tv/InputPanel.svelte';
  import Banner from '../components/tv/Banner.svelte';
  import { live } from '../lib/live.svelte';

  onMount(() => {
    live.connect(60);
    document.title = 'Race Hub — TV';
  });

  const transparent = new URLSearchParams(location.search).has('transparent');
</script>

<Stage width={1920} height={1080}>
  <div class="tv" class:transparent>
    <TopBar />
    <TimingTower />
    <LiveMap />
    <RunHistory />
    <LowerThird />
    <InputPanel />
    <Banner />
    {#if !live.connected}
      <div class="offline">
        <span class="label">{live.everConnected ? 'Connection lost — reconnecting…' : 'Connecting to Race Hub…'}</span>
      </div>
    {/if}
  </div>
</Stage>

<style>
  .tv {
    position: absolute;
    inset: 0;
    background: radial-gradient(ellipse at 50% 0%, #121624 0%, var(--page) 60%);
  }
  .tv.transparent {
    background: transparent;
  }
  .offline {
    position: absolute;
    left: 50%;
    top: 50%;
    transform: translate(-50%, -50%);
    padding: 22px 36px;
    border-radius: 12px;
    background: rgba(11, 13, 18, 0.92);
    border: 1px solid var(--line);
    z-index: 20;
  }
  .offline .label {
    font-size: 28px;
    color: var(--ink);
  }
</style>
