// Wire format sent by the Race Hub server (see src/RaceHub.Core/Protocol/Messages.cs).

export type RunKind = 'circuit' | 'stage';
export type RunPhase = 'idle' | 'outLap' | 'preStart' | 'running' | 'finished';
export type SegmentResult = 'none' | 'sessionBest' | 'personalBest' | 'slower' | 'invalid';

export interface Telemetry {
  type: 'telemetry';
  ts: number;
  thr?: number;
  brk?: number;
  clu?: number;
  steer?: number;
  spd?: number;
  gear: number;
  rpm?: number;
  rpmMax?: number;
  pct?: number;
  time?: number;
  seg: number;
  dPB?: number;
  dLead?: number;
  valid: boolean;
  resets: number;
  x?: number;
  z?: number;
  pit: boolean;
  lim: boolean;
  gLat?: number;
  gLong?: number;
}

export interface SegmentInfo {
  index: number;
  time?: number;
  result: SegmentResult;
  deltaPB?: number;
  deltaSB?: number;
  pb?: number;
  sb?: number;
  sbHolder?: string;
}

export interface RunSegment {
  time?: number;
  result: SegmentResult;
}

export interface Run {
  number: number;
  driverId: string;
  kind: RunKind;
  completed: boolean;
  time?: number;
  valid: boolean;
  invalidReason?: string;
  result: SegmentResult;
  resets: number;
  segments: RunSegment[];
  at: string;
}

export interface Best {
  time?: number;
  driverId?: string;
  runNumber?: number;
}

export interface Timing {
  type: 'timing';
  kind: RunKind;
  phase: RunPhase;
  segmentLabel: string;
  segmentCount: number;
  runNumber?: number;
  driverId?: string;
  elapsed?: number;
  currentSegment: number;
  valid: boolean;
  invalidReason?: string;
  inPit: boolean;
  resets: number;
  segments: SegmentInfo[];
  last?: Run;
  personalBest?: Best;
  sessionBest?: Best;
  theoreticalBest?: number;
  sessionTheoreticalBest?: number;
}

export interface LeaderboardRow {
  pos?: number;
  driverId: string;
  best?: number;
  gap?: number;
  interval?: number;
  last?: number;
  lastResult: SegmentResult;
  lastValid: boolean;
  runs: number;
  validRuns: number;
  theoretical?: number;
  bestRunNumber?: number;
  segments: { time?: number; sb: boolean }[];
}

export interface Leaderboard {
  type: 'leaderboard';
  kind: RunKind;
  rows: LeaderboardRow[];
}

export interface Session {
  type: 'session';
  hasData: boolean;
  game: string;
  trackId: string;
  trackName: string;
  carId: string;
  carName: string;
  kind: RunKind;
  comboKey: string;
  trackLengthM?: number;
  segmentCount: number;
  gameSectors: boolean;
}

export interface Driver {
  id: string;
  name: string;
  code: string;
  color: string;
}

export interface Drivers {
  type: 'drivers';
  activeDriverId?: string;
  drivers: Driver[];
}

export interface History {
  type: 'history';
  runs: Run[];
}

export type EventName =
  | 'runStarted'
  | 'segmentCompleted'
  | 'runCompleted'
  | 'personalBest'
  | 'sessionRecord'
  | 'runInvalidated'
  | 'runAborted'
  | 'carReset'
  | 'bigImpact'
  | 'driverChanged'
  | 'pitEntry'
  | 'pitExit'
  | 'trackChanged'
  | 'sessionReset'
  | 'flagChanged';

export interface RaceEvent {
  type: 'event';
  name: EventName;
  ts: number;
  kind: RunKind;
  runNumber: number;
  driverId?: string;
  segment?: number;
  time?: number;
  result: SegmentResult;
  deltaPB?: number;
  deltaSB?: number;
  previousHolderId?: string;
  reason?: string;
  value?: number;
}

export interface ServerInfo {
  version: string;
  urls: string[];
  source: string;
}

export interface Snapshot {
  type: 'snapshot';
  server: ServerInfo;
  session: Session;
  drivers: Drivers;
  timing: Timing;
  leaderboard: Leaderboard;
  history: History;
}

export type ServerMessage = Snapshot | Telemetry | Timing | Leaderboard | Session | Drivers | History | RaceEvent;
