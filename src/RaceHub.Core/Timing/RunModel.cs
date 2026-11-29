using System;
using System.Collections.Generic;

namespace RaceHub.Core.Timing
{
    /// <summary>A circuit lap or a point-to-point rally stage.</summary>
    public enum RunKind
    {
        Circuit,
        Stage,
    }

    /// <summary>Broadcast colour of a segment or run.</summary>
    public enum SegmentResult
    {
        None,
        /// <summary>Purple: fastest of anyone this session.</summary>
        SessionBest,
        /// <summary>Green: the driver's personal best (or faster than their previous run in that mode).</summary>
        PersonalBest,
        /// <summary>Yellow: slower.</summary>
        Slower,
        /// <summary>Run didn't count (track limits, pit lane, manual).</summary>
        Invalid,
    }

    public enum CompareMode
    {
        /// <summary>Green when beating your personal best (F1 convention).</summary>
        PersonalBest,
        /// <summary>Green when beating your own previous run.</summary>
        PreviousRun,
    }

    public enum RunPhase
    {
        /// <summary>No data yet.</summary>
        Idle,
        /// <summary>Circuit: driving but no timed lap yet (out-lap from pits, after reset).</summary>
        OutLap,
        /// <summary>Stage: waiting at the start for the clock to begin.</summary>
        PreStart,
        /// <summary>A timed lap or stage is in progress.</summary>
        Running,
        /// <summary>Stage: crossed the finish; waiting for a restart.</summary>
        Finished,
    }

    /// <summary>A telemetry point kept with a run, used for live delta, ghosts and comparison charts.</summary>
    public struct TraceSample
    {
        public double Pct;
        public double Time;
        public double SpeedKmh;
        public double Throttle;
        public double Brake;
        public int Gear;
        public double X;
        public double Z;
    }

    /// <summary>A completed (or aborted) lap/stage.</summary>
    public sealed class RunRecord
    {
        public int Number { get; set; }
        public string DriverId { get; set; } = "";
        public RunKind Kind { get; set; }
        /// <summary>False when aborted before the line (driver change, reset, restart).</summary>
        public bool Completed { get; set; }
        /// <summary>Run time in seconds (NaN if not completed).</summary>
        public double Time { get; set; } = double.NaN;
        public bool Valid { get; set; }
        public string? InvalidReason { get; set; }
        public SegmentResult Result { get; set; }
        /// <summary>Per-segment times; NaN for segments not completed.</summary>
        public double[] SegmentTimes { get; set; } = Array.Empty<double>();
        public SegmentResult[] SegmentResults { get; set; } = Array.Empty<SegmentResult>();
        /// <summary>Whether each segment may count towards bests (run was valid when it was set).</summary>
        public bool[] SegmentValid { get; set; } = Array.Empty<bool>();
        public int Resets { get; set; }
        public DateTime CompletedAtUtc { get; set; } = DateTime.UtcNow;
        /// <summary>Kept only for runs that are someone's best (memory).</summary>
        public List<TraceSample>? Trace { get; set; }
        public ReferenceTrace? Reference { get; set; }

        public bool CountsForRecords => Completed && Valid && !double.IsNaN(Time);
    }

    /// <summary>
    /// Time as a function of progress for one run, for live delta: "how far behind am I
    /// compared with my best run at this point of the track?"
    /// </summary>
    public sealed class ReferenceTrace
    {
        private readonly double[] _pct;
        private readonly double[] _time;

        public ReferenceTrace(double[] pct, double[] time)
        {
            _pct = pct;
            _time = time;
        }

        public int Count => _pct.Length;
        public double StartPct => _pct.Length > 0 ? _pct[0] : 0;
        public double EndPct => _pct.Length > 0 ? _pct[_pct.Length - 1] : 0;

        /// <summary>Builds from strictly-increasing-progress samples plus the final run time at finishPct.</summary>
        public static ReferenceTrace? FromTrace(IList<TraceSample> trace, double totalTime, double finishPct)
        {
            if (trace.Count < 2 || double.IsNaN(totalTime)) return null;
            var pct = new List<double>(trace.Count + 1);
            var time = new List<double>(trace.Count + 1);
            double last = double.NegativeInfinity;
            foreach (var s in trace)
            {
                if (s.Pct <= last) continue;
                pct.Add(s.Pct);
                time.Add(s.Time);
                last = s.Pct;
            }
            if (finishPct > last)
            {
                pct.Add(finishPct);
                time.Add(totalTime);
            }
            return pct.Count < 2 ? null : new ReferenceTrace(pct.ToArray(), time.ToArray());
        }

        /// <summary>Reference time at a progress value; NaN outside the recorded range.</summary>
        public double TimeAt(double pct)
        {
            int n = _pct.Length;
            if (n == 0 || pct < _pct[0] || pct > _pct[n - 1]) return double.NaN;
            int lo = 0, hi = n - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (_pct[mid] <= pct) lo = mid; else hi = mid;
            }
            double span = _pct[hi] - _pct[lo];
            double f = span <= 0 ? 0 : (pct - _pct[lo]) / span;
            return _time[lo] + (_time[hi] - _time[lo]) * f;
        }
    }
}
