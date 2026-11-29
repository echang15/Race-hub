using System;
using System.Collections.Generic;
using RaceHub.Core.Events;
using RaceHub.Core.Telemetry;

namespace RaceHub.Core.Timing
{
    public sealed class RunEngineOptions
    {
        /// <summary>Segments per lap when the game doesn't report sectors.</summary>
        public int CircuitSegments { get; set; } = 3;
        /// <summary>Splits per stage when the game doesn't report them.</summary>
        public int StageSplits { get; set; } = 4;
        public CompareMode CompareMode { get; set; } = CompareMode.PersonalBest;
        /// <summary>Override run type detection.</summary>
        public RunKind? ForceKind { get; set; }
        /// <summary>A position jump this far beyond what speed explains counts as a reset/teleport.</summary>
        public double TeleportMarginM { get; set; } = 10;
        public double BigImpactG { get; set; } = 4.0;
        public double BigImpactCooldownS { get; set; } = 3.0;
        public double TraceIntervalS { get; set; } = 0.05;
        public double MinMovingKmh { get; set; } = 3;
        /// <summary>Weight of the newest value in live-delta smoothing (1 = no smoothing).</summary>
        public double DeltaSmoothing { get; set; } = 0.35;
        /// <summary>"Invalidate" pressed within this many seconds of a new run applies to the previous run.</summary>
        public double ManualInvalidateGraceS { get; set; } = 5;
    }

    /// <summary>The lap or stage currently being driven.</summary>
    public sealed class ActiveRun
    {
        public int Number { get; internal set; }
        public string DriverId { get; internal set; } = "";
        public RunKind Kind { get; internal set; }
        /// <summary>Elapsed run time in seconds.</summary>
        public double Elapsed { get; internal set; }
        public int SegmentIndex { get; internal set; }
        public double SegmentStart { get; internal set; }
        public double[] SegmentTimes { get; internal set; } = Array.Empty<double>();
        public SegmentResult[] SegmentResults { get; internal set; } = Array.Empty<SegmentResult>();
        public bool[] SegmentValid { get; internal set; } = Array.Empty<bool>();
        public bool Valid { get; internal set; } = true;
        public string? InvalidReason { get; internal set; }
        public bool VisitedPit { get; internal set; }
        public int Resets { get; internal set; }

        internal bool GameTimerSynced;
        internal readonly List<TraceSample> Trace = new List<TraceSample>();
        internal double LastTraceTime = double.NegativeInfinity;
        internal double LastTracePct = double.NegativeInfinity;

        public bool CountsSoFar => Valid && !VisitedPit;
    }

    /// <summary>
    /// Turns a stream of telemetry samples into runs (circuit laps or rally stages), segment results,
    /// live deltas and events. Not thread-safe: call from one thread (the host serializes access).
    /// </summary>
    public sealed class RunEngine
    {
        private const double CrossingDedupeS = 2.0;

        private readonly RunEngineOptions _opt;
        private readonly Func<string?> _activeDriver;
        private readonly Dictionary<string, ComboState> _combos = new Dictionary<string, ComboState>();

        private TelemetrySample? _prev;
        private ActiveRun? _run;
        private double _lastCrossingTs = double.NegativeInfinity;
        private double _lastImpactTs = double.NegativeInfinity;
        private double _timerStoppedSince = double.NaN;
        private bool _seenGameTimer;
        private bool _seenLastLapTime;
        private double _finishPendingSince = double.NaN;

        private RunRecord? _pendingCorrection;
        private double _pendingUntil;

        public RunEngine(RunEngineOptions? options = null, Func<string?>? activeDriver = null)
        {
            _opt = options ?? new RunEngineOptions();
            _activeDriver = activeDriver ?? (() => null);
        }

        public event Action<RaceEvent>? Event;

        public RunEngineOptions Options => _opt;
        public ComboState? Combo { get; private set; }
        public IEnumerable<ComboState> Combos => _combos.Values;
        public RunPhase Phase { get; private set; } = RunPhase.Idle;
        public ActiveRun? Current => _run;
        public RunRecord? LastCompleted { get; private set; }
        public TelemetrySample? LastSample => _prev;
        public double? DeltaToPersonalBest { get; private set; }
        public double? DeltaToLeader { get; private set; }
        /// <summary>Increments whenever timing or leaderboard state changes (cheap change detection).</summary>
        public int Version { get; private set; }

        // ------------------------------------------------------------------ main loop

        public void Process(TelemetrySample s)
        {
            if (!s.GameRunning || s.IsPaused) return;

            EnsureCombo(s);
            var combo = Combo!;

            if (_prev == null)
            {
                _prev = s.Clone();
                SetPhase(combo.Kind == RunKind.Circuit ? RunPhase.OutLap : RunPhase.PreStart);
                return;
            }

            var p = _prev;
            double dt = Math.Max(0, s.Timestamp - p.Timestamp);
            if (s.CurrentLapTime > 0) _seenGameTimer = true;
            if (s.LastLapTime > 0) _seenLastLapTime = true;

            DetectPit(p, s);
            DetectImpact(s);
            DetectFlags(p, s);
            ApplyPendingCorrection(p, s);
            bool teleported = DetectTeleport(p, s, dt, combo);

            if (combo.Kind == RunKind.Circuit) ProcessCircuit(p, s, dt, teleported, combo);
            else ProcessStage(p, s, dt, teleported, combo);

            if (_run != null && s.LapValid == false && _run.Valid && _run.Elapsed > 1.0)
                Invalidate(_run, "track limits", s.Timestamp);

            UpdateDelta(s, combo);
            _prev = s.Clone();
        }

        // ------------------------------------------------------------------ circuit

        private void ProcessCircuit(TelemetrySample p, TelemetrySample s, double dt, bool teleported, ComboState combo)
        {
            if (teleported)
            {
                if (_run != null) Abort("reset", s.Timestamp);
                SetPhase(RunPhase.OutLap);
                return;
            }

            if (p.CompletedLaps >= 0 && s.CompletedLaps >= 0 &&
                (s.CompletedLaps < p.CompletedLaps || s.CompletedLaps > p.CompletedLaps + 1))
            {
                if (_run != null) Abort("session restart", s.Timestamp);
                SetPhase(RunPhase.OutLap);
                return;
            }

            bool pctKnown = p.HasTrackPct && s.HasTrackPct;
            bool nearWrap = pctKnown && p.TrackPct > 0.85 && s.TrackPct < 0.15;
            bool counterKnown = p.CompletedLaps >= 0 && s.CompletedLaps >= 0;
            bool byCounter = counterKnown && s.CompletedLaps == p.CompletedLaps + 1;
            bool timerReset = p.CurrentLapTime > 2 && s.CurrentLapTime < p.CurrentLapTime - 1;
            bool recentCrossing = s.Timestamp - _lastCrossingTs < CrossingDedupeS;
            // Wrap alone only counts when the game gives us no lap counter to trust.
            bool byWrap = nearWrap && s.SpeedKmh > _opt.MinMovingKmh && !counterKnown;

            if (timerReset && recentCrossing)
            {
                // Timer caught up with a crossing we already detected: lock the new run onto it.
                if (_run != null && !_run.GameTimerSynced)
                {
                    _run.GameTimerSynced = true;
                    _run.Elapsed = s.CurrentLapTime;
                }
                timerReset = false;
            }

            bool crossing = byCounter || byWrap || (timerReset && (!pctKnown || nearWrap));
            if (!crossing && timerReset)
            {
                // Clock went back mid-lap: the game restarted the lap.
                if (_run != null) Abort("restart", s.Timestamp);
                SetPhase(RunPhase.OutLap);
                return;
            }
            if (crossing && recentCrossing) crossing = false;

            if (crossing)
            {
                _lastCrossingTs = s.Timestamp;
                double frac = CrossingFraction(p, s);
                bool timerJustReset = p.CurrentLapTime > 2 && s.CurrentLapTime < p.CurrentLapTime - 1;
                bool hasGameTimer = s.CurrentLapTime > 0 || p.CurrentLapTime > 0;

                if (Phase == RunPhase.Running && _run != null)
                {
                    double lapTime;
                    if (timerJustReset) lapTime = p.CurrentLapTime + Math.Max(0, dt - s.CurrentLapTime);
                    else if (hasGameTimer && s.CurrentLapTime >= p.CurrentLapTime && _run.GameTimerSynced) lapTime = s.CurrentLapTime;
                    else lapTime = _run.Elapsed + frac * dt;

                    // If the game already published the official time this frame, use it.
                    if (s.LastLapTime > 0 && Math.Abs(s.LastLapTime - p.LastLapTime) > 1e-6 && Math.Abs(s.LastLapTime - lapTime) < 1.0)
                        lapTime = s.LastLapTime;

                    Finalize(lapTime, 1.0, s);
                }
                else if (_run != null)
                {
                    _run = null;
                }

                double initial;
                bool synced;
                if (timerJustReset) { initial = s.CurrentLapTime; synced = true; }
                else if (hasGameTimer) { initial = (1 - frac) * dt; synced = false; }
                else { initial = (1 - frac) * dt; synced = false; }

                StartRun(s, combo, initial, synced);
                SetPhase(RunPhase.Running);
                return;
            }

            if (Phase != RunPhase.Running || _run == null) return;

            double elapsedBefore = _run.Elapsed;
            AdvanceElapsed(_run, p, s, dt);
            AdvanceSegments(_run, p, s, elapsedBefore, combo);
            RecordTrace(_run, s, combo);
        }

        // ------------------------------------------------------------------ stage

        private void ProcessStage(TelemetrySample p, TelemetrySample s, double dt, bool teleported, ComboState combo)
        {
            bool timerBack = p.CurrentLapTime > 1 && s.CurrentLapTime < p.CurrentLapTime - 1;
            bool pctBackToStart = p.HasTrackPct && s.HasTrackPct && p.TrackPct > 0.03 && s.TrackPct < 0.01;
            bool hasGameTimer = s.CurrentLapTime > 0 || p.CurrentLapTime > 0;

            if (Phase == RunPhase.Running && _run != null)
            {
                if (timerBack || pctBackToStart)
                {
                    _finishPendingSince = double.NaN;
                    Abort("restart", s.Timestamp);
                    SetPhase(RunPhase.PreStart);
                    TryStartStage(p, s, combo, afterRestart: true);
                    return;
                }

                if (teleported)
                {
                    _run.Resets++;
                    Emit(new RaceEvent { Type = RaceEventType.CarReset, Timestamp = s.Timestamp, Value = _run.Resets }, _run);
                    Version++;
                }

                // Authoritative finish signals: the game's counter or its official stage time.
                bool byCounter = p.CompletedLaps >= 0 && s.CompletedLaps == p.CompletedLaps + 1;
                bool byLastLap = s.LastLapTime > 0 && Math.Abs(s.LastLapTime - p.LastLapTime) > 1e-6;
                // Soft signals: progress reached the end, or the clock stopped near the end.
                bool byPct = s.HasTrackPct && s.TrackPct >= 0.999 && p.HasTrackPct && p.TrackPct < 0.999;

                bool timerStopped = hasGameTimer && s.CurrentLapTime > 0 && Math.Abs(s.CurrentLapTime - p.CurrentLapTime) < 1e-9 && s.HasTrackPct && s.TrackPct > 0.98;
                if (timerStopped)
                {
                    if (double.IsNaN(_timerStoppedSince)) _timerStoppedSince = s.Timestamp;
                }
                else _timerStoppedSince = double.NaN;
                bool byTimerStop = !double.IsNaN(_timerStoppedSince) && s.Timestamp - _timerStoppedSince > 0.5;

                if ((byPct || byTimerStop) && double.IsNaN(_finishPendingSince)) _finishPendingSince = s.Timestamp;
                // If the game reports finishes itself, give it a moment to publish the official time.
                bool gameReportsFinish = s.CompletedLaps >= 0 || _seenLastLapTime;
                bool softTimeout = !double.IsNaN(_finishPendingSince) &&
                                   (!gameReportsFinish || s.Timestamp - _finishPendingSince >= 1.5);

                if (byCounter || byLastLap || softTimeout)
                {
                    double time;
                    if (byLastLap) time = s.LastLapTime;
                    else if (hasGameTimer && _run.GameTimerSynced) time = Math.Max(s.CurrentLapTime, p.CurrentLapTime);
                    else time = _run.Elapsed + dt;

                    // Progress-only finish: extrapolate the last few metres to the line.
                    if (!byCounter && !byLastLap && !byTimerStop && s.HasTrackPct && s.TrackPct < 1.0)
                    {
                        double length = s.TrackLengthM > 0 ? s.TrackLengthM : combo.TrackLengthM;
                        double v = s.SpeedKmh / 3.6;
                        if (length > 0 && v > 1) time += (1.0 - s.TrackPct) * length / v;
                    }

                    double finishPct = s.HasTrackPct ? Math.Max(s.TrackPct, _run.LastTracePct) : 1.0;
                    Finalize(time, finishPct, s);
                    SetPhase(RunPhase.Finished);
                    _timerStoppedSince = double.NaN;
                    _finishPendingSince = double.NaN;
                    return;
                }

                double elapsedBefore = _run.Elapsed;
                AdvanceElapsed(_run, p, s, dt);
                AdvanceSegments(_run, p, s, elapsedBefore, combo);
                RecordTrace(_run, s, combo);
                return;
            }

            if (Phase == RunPhase.Finished)
            {
                bool backToZero = hasGameTimer ? (timerBack || s.CurrentLapTime == 0) : (s.HasTrackPct && s.TrackPct < 0.01);
                if (!backToZero && !pctBackToStart) return;
                SetPhase(RunPhase.PreStart);
                TryStartStage(p, s, combo, afterRestart: timerBack);
                return;
            }

            // PreStart / OutLap / Idle
            if (Phase != RunPhase.PreStart) SetPhase(RunPhase.PreStart);
            TryStartStage(p, s, combo, afterRestart: timerBack);
        }

        private void TryStartStage(TelemetrySample p, TelemetrySample s, ComboState combo, bool afterRestart)
        {
            bool start;
            double initial = 0;
            bool synced = false;
            if (s.CurrentLapTime > 0)
            {
                // Clock started counting from zero (or restarted straight into counting).
                start = (p.CurrentLapTime == 0 || afterRestart) && s.CurrentLapTime < 5;
                initial = s.CurrentLapTime;
                synced = true;
            }
            else if (!_seenGameTimer)
            {
                // No game clock: start when the car pulls away from the start.
                start = s.HasTrackPct && s.TrackPct < 0.02 && s.SpeedKmh > _opt.MinMovingKmh && p.SpeedKmh <= _opt.MinMovingKmh;
            }
            else start = false; // the game has a clock: wait for it
            if (!start) return;
            StartRun(s, combo, initial, synced);
            SetPhase(RunPhase.Running);
        }

        // ------------------------------------------------------------------ shared run mechanics

        private void StartRun(TelemetrySample s, ComboState combo, double initialElapsed, bool synced)
        {
            int n = combo.SegmentCount;
            var run = new ActiveRun
            {
                Number = combo.NextRunNumber++,
                DriverId = _activeDriver() ?? "",
                Kind = combo.Kind,
                Elapsed = initialElapsed,
                SegmentIndex = 0,
                SegmentStart = 0,
                SegmentTimes = DriverStats.NaNArray(n),
                SegmentResults = new SegmentResult[n],
                SegmentValid = new bool[n],
                GameTimerSynced = synced,
            };
            if (s.InPitLane) run.VisitedPit = true;
            _run = run;
            Emit(new RaceEvent { Type = RaceEventType.RunStarted, Timestamp = s.Timestamp }, run);
            Version++;
        }

        private void AdvanceElapsed(ActiveRun run, TelemetrySample p, TelemetrySample s, double dt)
        {
            if (!run.GameTimerSynced && p.CurrentLapTime > 2 && s.CurrentLapTime < p.CurrentLapTime - 1)
                run.GameTimerSynced = true;
            if (!run.GameTimerSynced && run.Kind == RunKind.Stage && p.CurrentLapTime == 0 && s.CurrentLapTime > 0)
                run.GameTimerSynced = true;

            if (run.GameTimerSynced && s.CurrentLapTime > 0) run.Elapsed = s.CurrentLapTime;
            else run.Elapsed += dt;
        }

        private void AdvanceSegments(ActiveRun run, TelemetrySample p, TelemetrySample s, double elapsedBefore, ComboState combo)
        {
            int n = combo.SegmentCount;
            if (combo.GameSectors)
            {
                if (s.CurrentSector >= 1 && p.CurrentSector >= 1 && s.CurrentSector == p.CurrentSector + 1)
                {
                    int k = p.CurrentSector - 1;
                    if (k == run.SegmentIndex && k < n - 1) CompleteSegment(run, k, run.Elapsed, s.Timestamp, combo);
                    else if (k > run.SegmentIndex && k < n - 1)
                    {
                        // Missed a sector change (data gap): skip ahead without a time.
                        run.SegmentIndex = k + 1;
                        run.SegmentStart = run.Elapsed;
                    }
                }
                return;
            }

            if (!p.HasTrackPct || !s.HasTrackPct || s.TrackPct <= p.TrackPct) return;
            if (combo.Kind == RunKind.Circuit && run.Elapsed < 3 && p.TrackPct > 0.5) return; // stale progress just after the line
            while (run.SegmentIndex < n - 1)
            {
                double b = combo.Boundary(run.SegmentIndex);
                if (!(p.TrackPct < b && s.TrackPct >= b)) break;
                double f = (b - p.TrackPct) / (s.TrackPct - p.TrackPct);
                double t = elapsedBefore + (run.Elapsed - elapsedBefore) * f;
                CompleteSegment(run, run.SegmentIndex, t, s.Timestamp, combo);
            }
        }

        private void CompleteSegment(ActiveRun run, int k, double atTime, double timestamp, ComboState combo)
        {
            double segTime = atTime - run.SegmentStart;
            bool valid = run.CountsSoFar;
            var stats = combo.Stats(run.DriverId);
            double pb = stats.BestSegments.Length > k ? stats.BestSegments[k] : double.NaN;
            double sb = combo.SessionBestSegments.Length > k ? combo.SessionBestSegments[k] : double.NaN;
            double prev = stats.Last != null && stats.Last.SegmentTimes.Length > k ? stats.Last.SegmentTimes[k] : double.NaN;

            SegmentResult result;
            if (!valid) result = SegmentResult.Invalid;
            else if (double.IsNaN(sb) || segTime < sb) result = SegmentResult.SessionBest;
            else
            {
                double cmp = _opt.CompareMode == CompareMode.PersonalBest ? pb : prev;
                result = double.IsNaN(cmp) || segTime < cmp ? SegmentResult.PersonalBest : SegmentResult.Slower;
            }

            run.SegmentTimes[k] = segTime;
            run.SegmentResults[k] = result;
            run.SegmentValid[k] = valid;
            run.SegmentStart = atTime;
            run.SegmentIndex = k + 1;

            Emit(new RaceEvent
            {
                Type = RaceEventType.SegmentCompleted,
                Timestamp = timestamp,
                Segment = k,
                Time = segTime,
                Result = result,
                DeltaToPersonalBest = double.IsNaN(pb) ? (double?)null : segTime - pb,
                DeltaToSessionBest = double.IsNaN(sb) ? (double?)null : segTime - sb,
            }, run);
            Version++;
        }

        private void RecordTrace(ActiveRun run, TelemetrySample s, ComboState combo)
        {
            if (!s.HasTrackPct) return;
            if (combo.Kind == RunKind.Circuit && run.Elapsed < 3 && s.TrackPct > 0.5) return;
            if (s.TrackPct <= run.LastTracePct) return;
            if (run.Elapsed - run.LastTraceTime < _opt.TraceIntervalS) return;
            run.Trace.Add(new TraceSample
            {
                Pct = s.TrackPct,
                Time = run.Elapsed,
                SpeedKmh = s.SpeedKmh,
                Throttle = s.Throttle,
                Brake = s.Brake,
                Gear = s.Gear,
                X = s.WorldX,
                Z = s.WorldZ,
            });
            run.LastTracePct = s.TrackPct;
            run.LastTraceTime = run.Elapsed;
        }

        private void Finalize(double time, double finishPct, TelemetrySample s)
        {
            var run = _run!;
            var combo = Combo!;
            int last = combo.SegmentCount - 1;
            if (run.SegmentIndex == last) CompleteSegment(run, last, time, s.Timestamp, combo);

            bool valid = run.CountsSoFar;
            string? reason = run.InvalidReason ?? (run.VisitedPit ? "pit lane" : null);
            var stats = combo.Stats(run.DriverId);
            double prevSb = combo.SessionBest?.Time ?? double.NaN;
            string? prevHolder = combo.SessionBest?.DriverId;
            double prevPb = stats.Best?.Time ?? double.NaN;
            double prevRun = stats.Last?.Time ?? double.NaN;

            SegmentResult result;
            if (!valid) result = SegmentResult.Invalid;
            else if (double.IsNaN(prevSb) || time < prevSb) result = SegmentResult.SessionBest;
            else
            {
                double cmp = _opt.CompareMode == CompareMode.PersonalBest ? prevPb : prevRun;
                result = double.IsNaN(cmp) || time < cmp ? SegmentResult.PersonalBest : SegmentResult.Slower;
            }

            var record = new RunRecord
            {
                Number = run.Number,
                DriverId = run.DriverId,
                Kind = run.Kind,
                Completed = true,
                Time = time,
                Valid = valid,
                InvalidReason = valid ? null : reason,
                Result = result,
                SegmentTimes = run.SegmentTimes,
                SegmentResults = run.SegmentResults,
                SegmentValid = run.SegmentValid,
                Resets = run.Resets,
                CompletedAtUtc = DateTime.UtcNow,
                Trace = run.Trace,
            };
            record.Reference = ReferenceTrace.FromTrace(run.Trace, time, finishPct);

            _run = null;
            combo.Add(record);
            LastCompleted = record;
            _pendingCorrection = record;
            _pendingUntil = s.Timestamp + 3.0;

            EmitRecord(new RaceEvent
            {
                Type = RaceEventType.RunCompleted,
                Timestamp = s.Timestamp,
                Time = time,
                Result = result,
                DeltaToPersonalBest = double.IsNaN(prevPb) ? (double?)null : time - prevPb,
                DeltaToSessionBest = double.IsNaN(prevSb) ? (double?)null : time - prevSb,
                Reason = valid ? null : reason,
            }, record);

            if (valid && result == SegmentResult.SessionBest)
            {
                EmitRecord(new RaceEvent
                {
                    Type = RaceEventType.SessionRecord,
                    Timestamp = s.Timestamp,
                    Time = time,
                    Result = result,
                    DeltaToSessionBest = double.IsNaN(prevSb) ? (double?)null : time - prevSb,
                    DeltaToPersonalBest = double.IsNaN(prevPb) ? (double?)null : time - prevPb,
                    PreviousHolderId = prevHolder,
                }, record);
            }
            else if (valid && (double.IsNaN(prevPb) || time < prevPb))
            {
                EmitRecord(new RaceEvent
                {
                    Type = RaceEventType.PersonalBest,
                    Timestamp = s.Timestamp,
                    Time = time,
                    Result = SegmentResult.PersonalBest,
                    DeltaToPersonalBest = double.IsNaN(prevPb) ? (double?)null : time - prevPb,
                    DeltaToSessionBest = double.IsNaN(prevSb) ? (double?)null : time - prevSb,
                }, record);
            }
            Version++;
        }

        /// <summary>The game often publishes the official lap time a few frames after the line; adopt it.</summary>
        private void ApplyPendingCorrection(TelemetrySample p, TelemetrySample s)
        {
            var rec = _pendingCorrection;
            if (rec == null) return;
            if (s.Timestamp > _pendingUntil)
            {
                _pendingCorrection = null;
                return;
            }
            if (!(s.LastLapTime > 0) || Math.Abs(s.LastLapTime - p.LastLapTime) < 1e-6) return;

            double diff = s.LastLapTime - rec.Time;
            if (Math.Abs(diff) < 1.0 && Math.Abs(diff) > 1e-4)
            {
                rec.Time = s.LastLapTime;
                int last = rec.SegmentTimes.Length - 1;
                if (last >= 0 && !double.IsNaN(rec.SegmentTimes[last])) rec.SegmentTimes[last] += diff;
                if (rec.Trace != null)
                    rec.Reference = ReferenceTrace.FromTrace(rec.Trace, rec.Time, rec.Reference?.EndPct ?? 1.0);
                if (Combo != null)
                {
                    // The official time can change the ranking (e.g. no longer quicker than the record).
                    if (rec.Valid) rec.Result = Combo.ClassifyAgainstEarlier(rec, _opt.CompareMode);
                    Combo.Rebuild();
                }
                Version++;
            }
            _pendingCorrection = null;
        }

        private void Abort(string reason, double timestamp)
        {
            var run = _run;
            if (run == null) return;
            _run = null;
            var combo = Combo!;

            bool anySegment = false;
            foreach (var t in run.SegmentTimes) if (!double.IsNaN(t)) { anySegment = true; break; }
            if (anySegment)
            {
                combo.Add(new RunRecord
                {
                    Number = run.Number,
                    DriverId = run.DriverId,
                    Kind = run.Kind,
                    Completed = false,
                    Valid = false,
                    InvalidReason = reason,
                    Result = SegmentResult.Invalid,
                    SegmentTimes = run.SegmentTimes,
                    SegmentResults = run.SegmentResults,
                    SegmentValid = run.SegmentValid,
                    Resets = run.Resets,
                });
            }

            // A run that only just started (e.g. driver swap right at the line) isn't worth announcing.
            if (anySegment || run.Elapsed >= 1.0)
                Emit(new RaceEvent { Type = RaceEventType.RunAborted, Timestamp = timestamp, Reason = reason, Time = run.Elapsed }, run);
            Version++;
        }

        private void Invalidate(ActiveRun run, string reason, double timestamp)
        {
            if (!run.Valid) return;
            run.Valid = false;
            run.InvalidReason = reason;
            Emit(new RaceEvent { Type = RaceEventType.RunInvalidated, Timestamp = timestamp, Reason = reason, Time = run.Elapsed }, run);
            Version++;
        }

        // ------------------------------------------------------------------ detectors

        private void DetectPit(TelemetrySample p, TelemetrySample s)
        {
            if (s.InPitLane != p.InPitLane)
                Emit(new RaceEvent { Type = s.InPitLane ? RaceEventType.PitEntry : RaceEventType.PitExit, Timestamp = s.Timestamp }, _run);
            if (s.InPitLane && _run != null && !_run.VisitedPit)
            {
                _run.VisitedPit = true;
                Version++;
            }
        }

        private void DetectImpact(TelemetrySample s)
        {
            double g = Math.Sqrt(s.GLat * s.GLat + s.GLong * s.GLong);
            if (g < _opt.BigImpactG || s.Timestamp - _lastImpactTs < _opt.BigImpactCooldownS) return;
            _lastImpactTs = s.Timestamp;
            Emit(new RaceEvent { Type = RaceEventType.BigImpact, Timestamp = s.Timestamp, Value = Math.Round(g, 1) }, _run);
        }

        private void DetectFlags(TelemetrySample p, TelemetrySample s)
        {
            if (s.Flags != p.Flags)
                Emit(new RaceEvent { Type = RaceEventType.FlagChanged, Timestamp = s.Timestamp, Reason = s.Flags.ToString() }, _run);
        }

        private bool DetectTeleport(TelemetrySample p, TelemetrySample s, double dt, ComboState combo)
        {
            if (dt <= 0 || dt > 2.0) return false;
            double expected = Math.Max(p.SpeedKmh, s.SpeedKmh) / 3.6 * dt * 1.5 + _opt.TeleportMarginM;
            if (p.HasWorldPosition && s.HasWorldPosition)
            {
                double dx = s.WorldX - p.WorldX, dy = s.WorldY - p.WorldY, dz = s.WorldZ - p.WorldZ;
                return Math.Sqrt(dx * dx + dy * dy + dz * dz) > expected;
            }
            double length = s.TrackLengthM > 0 ? s.TrackLengthM : combo.TrackLengthM;
            if (p.HasTrackPct && s.HasTrackPct && length > 0)
            {
                double d = Math.Abs(s.TrackPct - p.TrackPct);
                if (combo.Kind == RunKind.Circuit) d = Math.Min(d, 1 - d);
                return d * length > expected;
            }
            return false;
        }

        private static double CrossingFraction(TelemetrySample p, TelemetrySample s)
        {
            if (!p.HasTrackPct || !s.HasTrackPct) return 1.0;
            double before = 1 - p.TrackPct;
            double after = s.TrackPct;
            double total = before + after;
            if (total <= 0 || before < 0 || after < 0) return 1.0;
            return before / total;
        }

        // ------------------------------------------------------------------ live delta

        private void UpdateDelta(TelemetrySample s, ComboState combo)
        {
            var run = _run;
            if (Phase != RunPhase.Running || run == null || !s.HasTrackPct || run.Elapsed < 0.3 ||
                (combo.Kind == RunKind.Circuit && run.Elapsed < 3 && s.TrackPct > 0.5))
            {
                DeltaToPersonalBest = null;
                DeltaToLeader = null;
                return;
            }
            var pbRef = combo.Stats(run.DriverId).Best?.Reference;
            var sbRef = combo.SessionBest?.Reference;
            DeltaToPersonalBest = Smooth(DeltaToPersonalBest, pbRef == null ? double.NaN : run.Elapsed - pbRef.TimeAt(s.TrackPct));
            DeltaToLeader = Smooth(DeltaToLeader, sbRef == null ? double.NaN : run.Elapsed - sbRef.TimeAt(s.TrackPct));
        }

        private double? Smooth(double? previous, double value)
        {
            if (double.IsNaN(value)) return null;
            if (previous == null) return value;
            double a = _opt.DeltaSmoothing;
            return previous.Value + (value - previous.Value) * a;
        }

        // ------------------------------------------------------------------ commands

        /// <summary>Call after the roster's active driver changed. A run in progress is voided.</summary>
        public void OnActiveDriverChanged(string? driverId, double timestamp)
        {
            if (_run != null)
            {
                Abort("driver change", timestamp);
                if (Combo != null) SetPhase(Combo.Kind == RunKind.Circuit ? RunPhase.OutLap : RunPhase.PreStart);
            }
            Emit(new RaceEvent { Type = RaceEventType.DriverChanged, Timestamp = timestamp, DriverId = driverId }, null);
            Version++;
        }

        /// <summary>
        /// Manually invalidates the current run, or the previous one if the current run only just
        /// started (you pressed the button right after crossing the line).
        /// </summary>
        public bool InvalidateCurrentOrLast(double timestamp)
        {
            if (_run != null && _run.Elapsed >= _opt.ManualInvalidateGraceS)
            {
                Invalidate(_run, "manual", timestamp);
                return true;
            }
            var last = LastCompleted;
            if (last != null && last.Valid && Combo != null)
            {
                last.Valid = false;
                last.InvalidReason = "manual";
                last.Result = SegmentResult.Invalid;
                for (int i = 0; i < last.SegmentValid.Length; i++) last.SegmentValid[i] = false;
                Combo.Rebuild();
                Emit(new RaceEvent { Type = RaceEventType.RunInvalidated, Timestamp = timestamp, Reason = "manual", RunNumber = last.Number, DriverId = last.DriverId, Kind = last.Kind, Time = last.Time }, null);
                Version++;
                return true;
            }
            if (_run != null)
            {
                Invalidate(_run, "manual", timestamp);
                return true;
            }
            return false;
        }

        /// <summary>Clears all runs for the current track/car combination.</summary>
        public void ResetSession(double timestamp)
        {
            _run = null;
            LastCompleted = null;
            _pendingCorrection = null;
            Combo?.Clear();
            if (Combo != null) Combo.NextRunNumber = 1;
            if (Combo != null) SetPhase(Combo.Kind == RunKind.Circuit ? RunPhase.OutLap : RunPhase.PreStart);
            DeltaToPersonalBest = null;
            DeltaToLeader = null;
            Emit(new RaceEvent { Type = RaceEventType.SessionReset, Timestamp = timestamp }, null);
            Version++;
        }

        // ------------------------------------------------------------------ helpers

        private void EnsureCombo(TelemetrySample s)
        {
            string key = s.ComboKey;
            if (Combo != null && Combo.Key == key)
            {
                if (Combo.Runs.Count == 0 && !Combo.GameSectors && s.SectorCount >= 2 && s.CurrentSector >= 1)
                {
                    Combo.TryReconfigure(s.SectorCount, true);
                    Version++;
                }
                if (s.TrackLengthM > 0) Combo.TrackLengthM = s.TrackLengthM;
                return;
            }

            if (Combo != null)
            {
                if (_run != null) Abort("track change", s.Timestamp);
                _prev = null;
                _seenGameTimer = false;
                _seenLastLapTime = false;
                _finishPendingSince = double.NaN;
                LastCompleted = null;
                _pendingCorrection = null;
                SetPhase(RunPhase.Idle);
            }

            if (!_combos.TryGetValue(key, out var combo))
            {
                var kind = _opt.ForceKind ?? (s.KindHint == RunKindHint.Stage ? RunKind.Stage : RunKind.Circuit);
                bool gameSectors = s.SectorCount >= 2 && s.CurrentSector >= 1;
                int segments = gameSectors ? s.SectorCount : (kind == RunKind.Circuit ? _opt.CircuitSegments : _opt.StageSplits);
                combo = new ComboState(key, kind, segments, gameSectors);
                _combos[key] = combo;
            }
            combo.GameName = s.GameName;
            combo.TrackId = s.TrackId;
            combo.TrackName = string.IsNullOrEmpty(s.TrackName) ? s.TrackId : s.TrackName;
            combo.CarId = s.CarId;
            combo.CarName = string.IsNullOrEmpty(s.CarName) ? s.CarId : s.CarName;
            if (s.TrackLengthM > 0) combo.TrackLengthM = s.TrackLengthM;
            Combo = combo;
            Emit(new RaceEvent { Type = RaceEventType.TrackChanged, Timestamp = s.Timestamp, Kind = combo.Kind }, null);
            Version++;
        }

        private void SetPhase(RunPhase phase)
        {
            if (Phase == phase) return;
            Phase = phase;
            Version++;
        }

        private void Emit(RaceEvent e, ActiveRun? run)
        {
            if (run != null)
            {
                e.RunNumber = run.Number;
                e.DriverId ??= run.DriverId;
                e.Kind = run.Kind;
            }
            else if (Combo != null && e.Type != RaceEventType.TrackChanged)
            {
                e.Kind = Combo.Kind;
            }
            Event?.Invoke(e);
        }

        private void EmitRecord(RaceEvent e, RunRecord record)
        {
            e.RunNumber = record.Number;
            e.DriverId ??= record.DriverId;
            e.Kind = record.Kind;
            Event?.Invoke(e);
        }
    }
}
