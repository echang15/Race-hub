<script lang="ts">
  import Driver from './views/Driver.svelte';
  import Home from './views/Home.svelte';
  import Tv from './views/Tv.svelte';

  // Tiny path router: the server serves index.html for every extension-less path.
  const path = location.pathname.replace(/\/+$/, '') || '/';
</script>

{#if path === '/tv'}
  <Tv />
{:else if path === '/driver'}
  <Driver />
{:else}
  <Home />
{/if}
