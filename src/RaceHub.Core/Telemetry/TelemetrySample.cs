using System;

namespace RaceHub.Core.Telemetry
{
    /// <summary>What kind of run the game is in, if the adapter knows.</summary>
    public enum RunKindHint
    {
        Unknown = 0,
        Circuit = 1,
        Stage = 2,
    }

    [Flags]
    public enum RaceFlags
    {
        None = 0,
        Green = 1,
        Yellow = 2,
        Blue = 4,
        White = 8,
        Checkered = 16,
        Black = 32,
        Red = 64,
    }

    /// <summary>
    /// One frame of telemetry, normalized and game-agnostic. The SimHub adapter fills this from
    /// SimHub's GameData; the simulator fills it from a synthetic car. Unknown values keep defaults.
    /// </summary>
    public sealed class TelemetrySample
    {
        // ---- Clock ----
        /// <summary>Monotonic time in seconds (any origin). Used for frame deltas.</summary>
        public double Timestamp { get; set; }

        // ---- Identity ----
        public string GameName { get; set; } = "";
        public string TrackId { get; set; } = "";
        public string TrackName { get; set; } = "";
        public string CarId { get; set; } = "";
        public string CarName { get; set; } = "";
        public double TrackLengthM { get; set; }
        public RunKindHint KindHint { get; set; }

        // ---- Game state ----
        public bool GameRunning { get; set; } = true;
        /// <summary>Paused, in a menu or watching a replay. The run engine ignores these frames.</summary>
        public bool IsPaused { get; set; }

        // ---- Driver inputs, 0..1 (steering -1..1) ----
        public double Throttle { get; set; }
        public double Brake { get; set; }
        public double Clutch { get; set; }
        public double Steering { get; set; }

        // ---- Car ----
        public double SpeedKmh { get; set; }
        /// <summary>-1 reverse, 0 neutral, 1+ forward gears.</summary>
        public int Gear { get; set; }
        public double Rpm { get; set; }
        public double MaxRpm { get; set; }
        public double GLat { get; set; }
        public double GLong { get; set; }
        public double GVert { get; set; }

        // ---- Position ----
        /// <summary>Lap or stage progress 0..1. NaN when unknown.</summary>
        public double TrackPct { get; set; } = double.NaN;
        public bool HasWorldPosition { get; set; }
        public double WorldX { get; set; }
        public double WorldY { get; set; }
        public double WorldZ { get; set; }

        // ---- Game-provided timing ----
        /// <summary>-1 when unknown.</summary>
        public int CompletedLaps { get; set; } = -1;
        /// <summary>Seconds; 0 when unknown or not running.</summary>
        public double CurrentLapTime { get; set; }
        /// <summary>Seconds; 0 when none yet.</summary>
        public double LastLapTime { get; set; }
        /// <summary>1-based current sector; 0 when unknown.</summary>
        public int CurrentSector { get; set; }
        public int SectorCount { get; set; }
        /// <summary>Null when the game doesn't report lap validity.</summary>
        public bool? LapValid { get; set; }
        public bool InPitLane { get; set; }
        public bool InPit { get; set; }
        public bool PitLimiter { get; set; }
        public RaceFlags Flags { get; set; }

        public bool HasTrackPct => !double.IsNaN(TrackPct);

        public string ComboKey => GameName + "|" + TrackId + "|" + CarId;

        public TelemetrySample Clone() => (TelemetrySample)MemberwiseClone();
    }
}
