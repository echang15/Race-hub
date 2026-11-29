import { svelte } from '@sveltejs/vite-plugin-svelte';
import { defineConfig } from 'vite';

// During development, run the simulator (dotnet run --project src/RaceHub.Simulator) and `npm run dev`;
// the dev server proxies the WebSocket and API to it.
const target = process.env.RACEHUB_SERVER ?? 'http://localhost:8899';

export default defineConfig({
  plugins: [svelte()],
  server: {
    host: true,
    proxy: {
      '/ws': { target, ws: true },
      '/api': { target },
    },
  },
  build: {
    target: 'es2020',
    chunkSizeWarningLimit: 800,
  },
});
