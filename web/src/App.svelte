<script lang="ts">
  import Home from './views/Home.svelte';
  import Tv from './views/Tv.svelte';

  // Tiny path router: the server serves index.html for every extension-less path.
  const path = location.pathname.replace(/\/+$/, '') || '/';
</script>

{#if path === '/tv'}
  <Tv />
{:else}
  <Home />
{/if}
