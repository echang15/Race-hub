import { formatDelta, formatTime, invalidReasonText } from './format';
import { RESULT } from './theme';
import type { Driver, RaceEvent } from './types';

export interface EventMessage {
  priority: number;
  title: string;
  name?: string;
  detail?: string;
  color: string;
  ink: string;
  accent?: string;
  duration: number;
}

/**
 * The on-screen wording for a race event, shared by the TV banners and the phone toasts (and, in
 * phase 5, matched by the WLED effects). Returns null for events that don't get a banner.
 */
export function describeEvent(e: RaceEvent, driver: (id?: string) => Driver | undefined): EventMessage | null {
  const d = driver(e.driverId);
  const stage = e.kind === 'stage';
  switch (e.name) {
    case 'sessionRecord': {
      const prev = driver(e.previousHolderId);
      const parts = [formatTime(e.time)];
      if (e.deltaSB != null) parts.push(formatDelta(e.deltaSB));
      if (prev && prev.id !== d?.id) parts.push(`beats ${prev.code}`);
      return { priority: 5, title: stage ? 'Fastest stage' : 'Fastest lap', name: d?.name, detail: parts.join('   '), color: RESULT.sessionBest.fill, ink: '#fff', accent: d?.color, duration: 5500 };
    }
    case 'personalBest':
      return { priority: 4, title: 'Personal best', name: d?.name, detail: [formatTime(e.time), e.deltaPB != null ? formatDelta(e.deltaPB) : ''].join('   ').trim(), color: RESULT.personalBest.fill, ink: '#fff', accent: d?.color, duration: 4500 };
    case 'runInvalidated':
      return { priority: 3, title: stage ? 'Stage invalid' : 'Lap deleted', name: d?.name, detail: invalidReasonText(e.reason), color: '#4a4d57', ink: '#fff', accent: d?.color, duration: 3500 };
    case 'driverChanged':
      if (!d) return null;
      return { priority: 6, title: 'Driver change', name: d.name, detail: 'now driving', color: '#232838', ink: '#efefef', accent: d.color, duration: 4500 };
    case 'carReset':
      return { priority: 2, title: 'Reset', name: d?.name, detail: e.value ? `${e.value} this stage` : '', color: '#d29e00', ink: '#0b0b0b', accent: d?.color, duration: 3000 };
    case 'bigImpact':
      return { priority: 2, title: 'Big moment', name: d?.name, detail: e.value ? `${e.value.toFixed(1)} g` : '', color: '#c22d34', ink: '#fff', accent: d?.color, duration: 3000 };
    default:
      return null;
  }
}
