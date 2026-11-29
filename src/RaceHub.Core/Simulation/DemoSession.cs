using System;
using System.Collections.Generic;
using RaceHub.Core.Telemetry;
using RaceHub.Core.Util;

namespace RaceHub.Core.Simulation
{
    public enum DemoMode
    {
        Circuit,
        Stage,
    }

    public sealed class DemoDriver
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Code { get; set; } = "";
        public string Color { get; set; } = "#ffffff";
        /// <summary>0.9..1.0: multiplies grip and braking.</summary>
        public double Skill { get; set; } = 0.97;
        /// <summary>Random spread per corner zone (standard deviation of grip multiplier).</summary>
        public double Spread { get; set; } = 0.025;

        public static List<DemoDriver> Defaults() => new List<DemoDriver>
        {
            new DemoDriver { Id = "demo-alex", Name = "Alex Marsh", Code = "MAR", Color = "#338ced", Skill = 0.995, Spread = 0.02 },
            new DemoDriver { Id = "demo-sam", Name = "Sam Okafor", Code = "OKA", Color = "#e76624", Skill = 0.985, Spread = 0.03 },
            new DemoDriver { Id = "demo-jo", Name = "Jo Lindqvist", Code = "LIN", Color = "#00a888", Skill = 0.975, Spread = 0.025 },
            new DemoDriver { Id = "demo-riley", Name = "Riley Chen", Code = "CHE", Color = "#d28e05", Skill = 0.965, Spread = 0.035 },
        };
    }

    /// <summary>
    /// Produces realistic-looking telemetry for a hot-seat session without a game: a car lapping the
    /// synthetic circuit (or running the synthetic stage), with driver changes, out-laps, track-limit
    /// mistakes, stage resets and restarts. Used by the simulator app, demo mode and tests.
    /// </summary>
    public sealed class DemoSession
    {
        private enum State { Driving, Countdown, Finished }

        private const double PitSpeed = 60 / 3.6;
        private const double Gravity = 9.81;

        private readonly Random _rnd;
        private readonly CarParams _car;
        private readonly List<DemoDriver> _drivers;
        private int _driverIndex;

        private State _state;
        private double _s;              // distance along the lap/stage, metres
        private double _v;              // m/s
        private double _vPrev;
        private double _accelFiltered;
        private double[] _profile = Array.Empty<double>();
        private double _lapTimer;
        private double _lastLapTime;
        private int _completedLaps;
        private bool _lapValid = true;
        private bool _lapFromLine;
        private bool _inPitLane;
        private int _stintRuns;
        private bool _pendingDriverChange;
        private double _stateTimer;

        // Mistake for the current lap/stage: a zone where the driver runs wide / goes off.
        private double _mistakeAt = double.NaN;
        private bool _mistakeDone;
        private double _resetTimer = double.NaN;

        // Pedal / gearbox state
        private double _throttle, _brake, _clutch;
        private int _gear = 1;
        private double _clutchTimer;

        public DemoSession(DemoMode mode, IEnumerable<DemoDriver>? drivers = null, int seed = 1)
        {
            Mode = mode;
            _rnd = new Random(seed);
            _drivers = new List<DemoDriver>(drivers ?? DemoDriver.Defaults());
            if (_drivers.Count == 0) _drivers.AddRange(DemoDriver.Defaults());
            Track = mode == DemoMode.Circuit ? SyntheticTrack.Circuit() : SyntheticTrack.Stage(seed: 7);
            _car = mode == DemoMode.Circuit ? CarParams.Gt() : CarParams.Rally();

            if (mode == DemoMode.Circuit)
            {
                // Start in the pit lane before the line: the first lap is an out-lap.
                _state = State.Driving;
                _s = Track.Length * 0.86;
                _v = PitSpeed;
                _inPitLane = true;
                NewProfile();
            }
            else
            {
                EnterCountdown();
            }
        }

        public DemoMode Mode { get; }
        public SyntheticTrack Track { get; }
        public IReadOnlyList<DemoDriver> Drivers => _drivers;
        public DemoDriver ActiveDriver => _drivers[_driverIndex];
        public double SimTime { get; private set; }
        public int RunsPerStint { get; set; } = 3;
        public double MistakeChance { get; set; } = 0.12;
        /// <summary>Game sector boundaries for circuits (irregular, like a real track).</summary>
        public double[] SectorBoundaries { get; set; } = { 0.31, 0.68 };

        /// <summary>Raised when the session wants the next driver in the seat (call host.SetActiveDriver).</summary>
        public event Action<DemoDriver>? DriverChangeRequested;

        /// <summary>Exact times of timed laps/stages, for tests.</summary>
        public List<double> TrueRunTimes { get; } = new List<double>();

        public TelemetrySample Step(double dt)
        {
            SimTime += dt;
            if (_pendingDriverChange)
            {
                _pendingDriverChange = false;
                ChangeDriver();
            }

            if (Mode == DemoMode.Circuit) StepCircuit(dt);
            else StepStage(dt);

            UpdateInputs(dt);
            return BuildSample();
        }

        // ------------------------------------------------------------------ circuit

        private void StepCircuit(double dt)
        {
            double target = ProfileAt(_s);
            if (_inPitLane) target = Math.Min(target, PitSpeed);
            _vPrev = _v;
            _v = MoveTowards(_v, target, _car.Accel(_v) * dt * 1.2, _car.Decel(_v) * dt * 1.2);
            _s += _v * dt;
            _lapTimer += dt;

            if (_inPitLane && _s > Track.Length * 0.955) _inPitLane = false;

            if (!double.IsNaN(_mistakeAt) && !_mistakeDone && _s >= _mistakeAt && _s < _mistakeAt + 100)
            {
                _lapValid = false; // ran wide: track limits
                _mistakeDone = true;
            }

            if (_s >= Track.Length)
            {
                _s -= Track.Length;
                double overshoot = _v > 0 ? _s / _v : 0;
                double lapTime = _lapTimer - overshoot;
                bool timedLap = _lapFromLine;
                if (timedLap) TrueRunTimes.Add(lapTime);
                _lastLapTime = lapTime;
                _lapTimer = overshoot;
                _completedLaps++;
                _lapValid = true;
                _lapFromLine = true;

                if (timedLap) _stintRuns++;
                if (_stintRuns >= RunsPerStint && _drivers.Count > 1)
                {
                    _stintRuns = 0;
                    _pendingDriverChange = true;
                }
                NewProfile();
            }
        }

        // ------------------------------------------------------------------ stage

        private void EnterCountdown()
        {
            _state = State.Countdown;
            _stateTimer = 0;
            _s = 0;
            _v = 0;
            _vPrev = 0;
            _lapTimer = 0;
            _gear = 1;
            NewProfile();
        }

        private void StepStage(double dt)
        {
            _vPrev = _v;
            switch (_state)
            {
                case State.Countdown:
                    _stateTimer += dt;
                    _v = 0;
                    if (_stateTimer >= 3.0)
                    {
                        _state = State.Driving;
                        _lapTimer = 0;
                        _clutchTimer = 0.7; // launch
                    }
                    return;

                case State.Driving:
                    _lapTimer += dt;
                    if (!double.IsNaN(_resetTimer))
                    {
                        // Off the road: stop, then the game recovers the car a little way back.
                        _resetTimer += dt;
                        _v = Math.Max(0, _v - 12 * dt);
                        _s += _v * dt;
                        if (_resetTimer > 2.5)
                        {
                            _s = Math.Max(0, _s - 15);
                            _v = 0;
                            _resetTimer = double.NaN;
                        }
                        return;
                    }
                    double target = Math.Max(ProfileAt(_s), _s < 10 ? 3 : 0);
                    _v = MoveTowards(_v, target, _car.Accel(_v) * dt * 1.2, _car.Decel(_v) * dt * 1.2);
                    _s += _v * dt;

                    if (!double.IsNaN(_mistakeAt) && !_mistakeDone && _s >= _mistakeAt)
                    {
                        _mistakeDone = true;
                        _resetTimer = 0;
                    }

                    if (_s >= Track.Length)
                    {
                        double overshoot = _v > 0 ? (_s - Track.Length) / _v : 0;
                        _s = Track.Length;
                        _lastLapTime = _lapTimer - overshoot;
                        _lapTimer = _lastLapTime;
                        TrueRunTimes.Add(_lastLapTime);
                        _completedLaps++;
                        _state = State.Finished;
                        _stateTimer = 0;
                    }
                    return;

                case State.Finished:
                    _stateTimer += dt;
                    _v = Math.Max(0, _v - 8 * dt);
                    if (_stateTimer >= 5.0)
                    {
                        _stintRuns++;
                        if (_stintRuns >= RunsPerStint && _drivers.Count > 1)
                        {
                            _stintRuns = 0;
                            ChangeDriver();
                        }
                        EnterCountdown();
                    }
                    return;
            }
        }

        // ------------------------------------------------------------------ shared

        private void ChangeDriver()
        {
            _driverIndex = (_driverIndex + 1) % _drivers.Count;
            DriverChangeRequested?.Invoke(ActiveDriver);
            if (Mode == DemoMode.Circuit)
            {
                // New driver leaves the pits for an out-lap.
                _s = Track.Length * 0.86;
                _v = PitSpeed;
                _inPitLane = true;
                _lapFromLine = false;
                _lapTimer = 0;
                NewProfile();
            }
        }

        private void NewProfile()
        {
            var d = ActiveDriver;
            int n = Track.Count;
            int zones = Mode == DemoMode.Circuit ? 16 : 30;
            var zoneGrip = new double[zones];
            for (int i = 0; i < zones; i++) zoneGrip[i] = d.Skill * (1 + Gaussian() * d.Spread);

            _mistakeAt = double.NaN;
            _mistakeDone = false;
            int mistakeZone = -1;
            if (_rnd.NextDouble() < MistakeChance)
            {
                mistakeZone = _rnd.Next(1, zones - 1);
                zoneGrip[mistakeZone] *= 0.82;
                _mistakeAt = (mistakeZone + 0.5) / zones * Track.Length;
            }

            var grip = new double[n];
            for (int i = 0; i < n; i++)
            {
                double u = i / (double)n * zones - 0.5;
                int a = (int)Math.Floor(u);
                double f = u - a;
                int ia = ((a % zones) + zones) % zones;
                int ib = (ia + 1) % zones;
                if (!Track.Closed) { ia = Math.Max(0, Math.Min(zones - 1, a)); ib = Math.Min(zones - 1, ia + 1); }
                grip[i] = zoneGrip[ia] + (zoneGrip[ib] - zoneGrip[ia]) * f;
            }
            var car = new CarParams
            {
                TopSpeed = _car.TopSpeed,
                LateralGrip = _car.LateralGrip,
                Traction = _car.Traction,
                PowerPerMass = _car.PowerPerMass,
                Braking = _car.Braking * d.Skill,
                Drag = _car.Drag,
                MaxRpm = _car.MaxRpm,
                IdleRpm = _car.IdleRpm,
                GearTopKmh = _car.GearTopKmh,
            };
            _profile = Track.SpeedProfile(car, grip, standingStart: !Track.Closed);
        }

        private double ProfileAt(double s)
        {
            int n = _profile.Length;
            double u = s / Track.Ds;
            int i = (int)Math.Floor(u);
            double f = u - i;
            int a, b;
            if (Track.Closed) { a = ((i % n) + n) % n; b = (a + 1) % n; }
            else { a = Math.Max(0, Math.Min(n - 1, i)); b = Math.Min(n - 1, a + 1); }
            return _profile[a] + (_profile[b] - _profile[a]) * f;
        }

        private void UpdateInputs(double dt)
        {
            if (dt <= 0) return;
            double accel = (_v - _vPrev) / dt;
            _accelFiltered += (accel - _accelFiltered) * Math.Min(1, dt * 12);
            double a = _accelFiltered;
            double curvature = Math.Abs(Track.CurvatureAt(_s));

            double thrTarget, brkTarget;
            if (_state == State.Countdown)
            {
                thrTarget = _stateTimer > 1.5 ? 0.55 + 0.1 * Math.Sin(SimTime * 9) : 0.1;
                brkTarget = 0;
            }
            else if (_state == State.Finished || !double.IsNaN(_resetTimer) || _v < 0.5 && Mode == DemoMode.Stage && _state != State.Driving)
            {
                thrTarget = 0;
                brkTarget = _v > 1 ? 0.35 : 0;
            }
            else if (a < -1.0)
            {
                thrTarget = 0;
                brkTarget = MathUtil.Clamp01(-a / _car.Decel(_v) * 1.05);
            }
            else if (a > 0.4)
            {
                double max = Math.Max(0.5, _car.Accel(_v));
                thrTarget = MathUtil.Clamp01(0.35 + 0.7 * a / max);
                brkTarget = 0;
            }
            else
            {
                // Holding speed through a corner or on the limiter.
                thrTarget = curvature > 0.004 ? 0.45 + 0.15 * Math.Sin(SimTime * 3) : 0.95;
                brkTarget = 0;
            }
            if (_inPitLane) thrTarget = Math.Min(thrTarget, 0.4);

            _throttle = Approach(_throttle, thrTarget, dt * 7);
            _brake = Approach(_brake, brkTarget, dt * (brkTarget > _brake ? 12 : 6));

            // Gearbox: sequential with a clutch dab on each change (and a launch at the start of a stage).
            double kmh = _v * 3.6;
            var tops = _car.GearTopKmh;
            int desired = tops.Length;
            for (int g = 0; g < tops.Length; g++)
                if (kmh < tops[g] * 0.93) { desired = g + 1; break; }
            if (desired > _gear && kmh > tops[_gear - 1] * 0.92) { _gear++; _clutchTimer = Math.Max(_clutchTimer, 0.18); }
            else if (desired < _gear && _gear > 1 && kmh < tops[_gear - 2] * 0.78) { _gear--; _clutchTimer = Math.Max(_clutchTimer, 0.22); }
            if (_state == State.Countdown) { _gear = 1; _clutch = 1; }
            else
            {
                _clutchTimer = Math.Max(0, _clutchTimer - dt);
                double target = _clutchTimer > 0.1 ? 1 : (_clutchTimer > 0 ? _clutchTimer / 0.1 : 0);
                _clutch = Approach(_clutch, target, dt * 14);
            }
        }

        private TelemetrySample BuildSample()
        {
            var (x, z) = Track.PositionAt(Math.Min(_s, Track.Length));
            double k = Track.CurvatureAt(_s);
            double kmh = _v * 3.6;
            var tops = _car.GearTopKmh;
            double gearTop = tops[Math.Max(0, Math.Min(tops.Length - 1, _gear - 1))];
            double rpm = _car.IdleRpm + (_car.MaxRpm - _car.IdleRpm) * MathUtil.Clamp01(kmh / gearTop);
            if (_state == State.Countdown) rpm = _car.IdleRpm + (_car.MaxRpm - _car.IdleRpm) * _throttle * 0.7;

            double pct = Track.Closed ? _s / Track.Length : MathUtil.Clamp01(_s / Track.Length);
            int sector = 0;
            if (Mode == DemoMode.Circuit)
            {
                sector = 1;
                foreach (var b in SectorBoundaries) if (pct >= b) sector++;
            }

            return new TelemetrySample
            {
                Timestamp = SimTime,
                GameName = "Simulator",
                TrackId = Track.Id,
                TrackName = Mode == DemoMode.Circuit ? "Hub Ring" : "Forest Stage",
                CarId = Mode == DemoMode.Circuit ? "sim-gt" : "sim-rally2",
                CarName = Mode == DemoMode.Circuit ? "Simulator GT" : "Simulator Rally2",
                TrackLengthM = Track.Length,
                KindHint = Mode == DemoMode.Circuit ? RunKindHint.Circuit : RunKindHint.Stage,
                Throttle = _throttle,
                Brake = _brake,
                Clutch = _clutch,
                Steering = MathUtil.Clamp(-k * 28, -1, 1),
                SpeedKmh = kmh,
                Gear = _v < 0.3 && _state != State.Countdown && _state != State.Driving ? 0 : _gear,
                Rpm = rpm,
                MaxRpm = _car.MaxRpm,
                GLat = _v * _v * k / Gravity,
                GLong = _accelFiltered / Gravity,
                TrackPct = pct,
                HasWorldPosition = true,
                WorldX = x,
                WorldY = 0,
                WorldZ = z,
                CompletedLaps = _completedLaps,
                CurrentLapTime = _state == State.Countdown ? 0 : _lapTimer,
                LastLapTime = _lastLapTime,
                CurrentSector = sector,
                SectorCount = Mode == DemoMode.Circuit ? SectorBoundaries.Length + 1 : 0,
                LapValid = Mode == DemoMode.Circuit ? _lapValid : (bool?)null,
                InPitLane = _inPitLane,
                PitLimiter = _inPitLane,
            };
        }

        private double Gaussian()
        {
            double u1 = 1.0 - _rnd.NextDouble(), u2 = _rnd.NextDouble();
            return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Sin(2.0 * Math.PI * u2);
        }

        private static double MoveTowards(double v, double target, double up, double down)
        {
            if (target > v) return Math.Min(target, v + up);
            return Math.Max(target, v - down);
        }

        private static double Approach(double v, double target, double rate) => v + (target - v) * Math.Min(1, rate);
    }
}
