import type {
  Driver,
  Drivers,
  History,
  Leaderboard,
  RaceEvent,
  ServerInfo,
  ServerMessage,
  Session,
  Telemetry,
  Timing,
} from './types';

export interface TraceSample {
  t: number; // seconds, client clock
  thr: number;
  brk: number;
  clu: number;
}

const TRACE_SECONDS = 12;

/**
 * Live connection to the Race Hub server. Low-rate state (timing, leaderboard, drivers) is reactive
 * Svelte state; high-rate telemetry is kept in plain fields and read by animation-frame loops so a
 * 60 Hz stream never triggers component re-renders.
 */
export class LiveState {
  connected = $state(false);
  everConnected = $state(false);
  server = $state<ServerInfo | null>(null);
  session = $state<Session | null>(null);
  drivers = $state<Drivers>({ type: 'drivers', drivers: [] });
  timing = $state<Timing | null>(null);
  leaderboard = $state<Leaderboard | null>(null);
  history = $state<History>({ type: 'history', runs: [] });

  /** Latest telemetry frame (not reactive). */
  telemetry: Telemetry | null = null;
  /** performance.now() when the latest frame arrived. */
  telemetryAt = 0;
  /** Rolling pedal history for traces (not reactive). */
  trace: TraceSample[] = [];

  private ws: WebSocket | null = null;
  private retryMs = 500;
  private hz = 60;
  private eventListeners = new Set<(e: RaceEvent) => void>();
  private telemetryListeners = new Set<(t: Telemetry) => void>();

  connect(hz = 60) {
    this.hz = hz;
    this.open();
  }

  private open() {
    const proto = location.protocol === 'https:' ? 'wss' : 'ws';
    const ws = new WebSocket(`${proto}://${location.host}/ws?hz=${this.hz}`);
    this.ws = ws;
    ws.onopen = () => {
      this.connected = true;
      this.everConnected = true;
      this.retryMs = 500;
    };
    ws.onmessage = (ev) => {
      try {
        this.handle(JSON.parse(ev.data) as ServerMessage);
      } catch (err) {
        console.warn('bad message', err);
      }
    };
    ws.onclose = () => {
      this.connected = false;
      this.ws = null;
      setTimeout(() => this.open(), this.retryMs);
      this.retryMs = Math.min(5000, this.retryMs * 2);
    };
    ws.onerror = () => ws.close();
  }

  send(cmd: string, args: Record<string, unknown> = {}) {
    if (this.ws?.readyState === WebSocket.OPEN) this.ws.send(JSON.stringify({ type: 'command', cmd, ...args }));
  }

  onEvent(fn: (e: RaceEvent) => void): () => void {
    this.eventListeners.add(fn);
    return () => this.eventListeners.delete(fn);
  }

  onTelemetry(fn: (t: Telemetry) => void): () => void {
    this.telemetryListeners.add(fn);
    return () => this.telemetryListeners.delete(fn);
  }

  driver(id: string | undefined | null): Driver | undefined {
    if (!id) return undefined;
    return this.drivers.drivers.find((d) => d.id === id);
  }

  get activeDriver(): Driver | undefined {
    return this.driver(this.drivers.activeDriverId);
  }

  /** Run time that keeps ticking smoothly between frames (capped so a stalled feed doesn't run away). */
  liveRunTime(now = performance.now()): number | undefined {
    const t = this.telemetry?.time;
    if (t == null) return undefined;
    if (this.timing?.phase !== 'running') return t;
    const extra = Math.min(0.25, Math.max(0, (now - this.telemetryAt) / 1000));
    return t + extra;
  }

  private handle(msg: ServerMessage) {
    switch (msg.type) {
      case 'snapshot':
        this.server = msg.server;
        this.session = msg.session;
        this.drivers = msg.drivers;
        this.timing = msg.timing;
        this.leaderboard = msg.leaderboard;
        this.history = msg.history;
        break;
      case 'telemetry': {
        const now = performance.now();
        this.telemetry = msg;
        this.telemetryAt = now;
        const t = now / 1000;
        this.trace.push({ t, thr: msg.thr ?? 0, brk: msg.brk ?? 0, clu: msg.clu ?? 0 });
        const cutoff = t - TRACE_SECONDS;
        let drop = 0;
        while (drop < this.trace.length && this.trace[drop].t < cutoff) drop++;
        if (drop > 0) this.trace.splice(0, drop);
        for (const fn of this.telemetryListeners) fn(msg);
        break;
      }
      case 'timing':
        this.timing = msg;
        break;
      case 'leaderboard':
        this.leaderboard = msg;
        break;
      case 'session':
        this.session = msg;
        break;
      case 'drivers':
        this.drivers = msg;
        break;
      case 'history':
        this.history = msg;
        break;
      case 'event':
        for (const fn of this.eventListeners) fn(msg);
        break;
    }
  }
}

export const live = new LiveState();

/** Calls `fn` every animation frame until the returned function is called. */
export function everyFrame(fn: (now: number) => void): () => void {
  let id = 0;
  const loop = (now: number) => {
    fn(now);
    id = requestAnimationFrame(loop);
  };
  id = requestAnimationFrame(loop);
  return () => cancelAnimationFrame(id);
}
