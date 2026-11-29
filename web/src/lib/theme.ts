import type { SegmentResult } from './types';

// Colours validated with the dataviz palette checker against the dark panel surface (#151821).
// Pedals: blue / red / green pass all CVD checks at these steps (deutan ΔE 14.0).
export const PEDAL = {
  clutch: '#338ced',
  brake: '#c22d34',
  throttle: '#1db865',
} as const;

// Broadcast result colours (purple / green / yellow). These act as status signals: they are always
// shown with a time, a signed delta and/or a text tag, never colour alone (yellow↔green ΔE 7.9 protan).
export const RESULT: Record<SegmentResult, { fill: string; ink: string; tag: string }> = {
  sessionBest: { fill: '#9061f9', ink: '#ffffff', tag: 'BEST' },
  personalBest: { fill: '#129a4c', ink: '#ffffff', tag: 'PB' },
  slower: { fill: '#d29e00', ink: '#0b0b0b', tag: '' },
  invalid: { fill: '#4a4d57', ink: '#ffffff', tag: 'INVALID' },
  none: { fill: 'transparent', ink: '#efefef', tag: '' },
};

/** Delta colours: faster (negative) / slower (positive). Always shown with the sign. */
export const DELTA = {
  faster: '#129a4c',
  slower: '#c22d34',
} as const;

export const RPM = {
  low: '#1db865',
  mid: '#d29e00',
  high: '#c22d34',
  shift: '#338ced',
} as const;
