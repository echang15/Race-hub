<script lang="ts">
  import { qrPath } from '../lib/qr';

  let { text, size = 180 }: { text: string; size?: number } = $props();
  const qr = $derived(qrPath(text));
</script>

<svg width={size} height={size} viewBox="-2 -2 {qr.size + 4} {qr.size + 4}" role="img" aria-label="QR code for {text}">
  <rect x="-2" y="-2" width={qr.size + 4} height={qr.size + 4} fill="#ffffff" rx="1.5" />
  <path d={qr.path} fill="#0b0d12" shape-rendering="crispEdges" />
</svg>
