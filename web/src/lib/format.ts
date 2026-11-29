// Time and number formatting for broadcast-style displays.

/** 83.456 -> "1:23.456"; 9.5 -> "9.500" (or "0:09.500" with `minutes`). `decimals` 1..3. */
export function formatTime(seconds: number | undefined | null, decimals = 3, minutes = false): string {
  if (seconds == null || !isFinite(seconds)) return '—';
  const neg = seconds < 0;
  let s = Math.abs(seconds);
  const factor = 10 ** decimals;
  // Truncate rather than round so a running clock never shows a value it hasn't reached.
  s = Math.floor(s * factor + 1e-6) / factor;
  const m = Math.floor(s / 60);
  const rest = s - m * 60;
  const secText = rest.toFixed(decimals);
  const body = m > 0 || minutes ? `${m}:${secText.padStart(decimals + 3, '0')}` : secText;
  return neg ? `-${body}` : body;
}

/** Signed delta: -0.214 -> "−0.214", 0.087 -> "+0.087". */
export function formatDelta(seconds: number | undefined | null, decimals = 3): string {
  if (seconds == null || !isFinite(seconds)) return '';
  const sign = seconds < 0 ? '−' : '+';
  const abs = Math.abs(seconds);
  if (abs >= 60) return sign + formatTime(abs, decimals);
  return sign + abs.toFixed(decimals);
}

export function formatSpeed(kmh: number | undefined): string {
  if (kmh == null || !isFinite(kmh)) return '0';
  return Math.round(kmh).toString();
}

export function gearLabel(gear: number): string {
  if (gear < 0) return 'R';
  if (gear === 0) return 'N';
  return gear.toString();
}

export function pct(v: number | undefined): number {
  if (v == null || !isFinite(v)) return 0;
  return Math.max(0, Math.min(1, v));
}

export function segmentName(label: string, index: number): string {
  return label === 'S' ? `S${index + 1}` : `${label} ${index + 1}`;
}

export function invalidReasonText(reason?: string): string {
  switch (reason) {
    case 'track limits': return 'TRACK LIMITS';
    case 'pit lane': return 'PIT LANE';
    case 'manual': return 'DELETED';
    default: return reason ? reason.toUpperCase() : 'INVALID';
  }
}
