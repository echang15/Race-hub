using System;
using System.Collections.Generic;
using System.Linq;

namespace RaceHub.Core.Timing
{
    /// <summary>Per-driver numbers for one track+car (or stage+car) combination.</summary>
    public sealed class DriverStats
    {
        public DriverStats(string driverId, int segments)
        {
            DriverId = driverId;
            BestSegments = NaNArray(segments);
        }

        public string DriverId { get; }
        /// <summary>Best valid completed run.</summary>
        public RunRecord? Best { get; internal set; }
        /// <summary>Most recent completed run, valid or not.</summary>
        public RunRecord? Last { get; internal set; }
        public double[] BestSegments { get; internal set; }
        public int Runs { get; internal set; }
        public int ValidRuns { get; internal set; }

        /// <summary>Sum of best segments, NaN until every segment has a time.</summary>
        public double TheoreticalBest
        {
            get
            {
                if (BestSegments.Length == 0) return double.NaN;
                double sum = 0;
                foreach (var t in BestSegments)
                {
                    if (double.IsNaN(t)) return double.NaN;
                    sum += t;
                }
                return sum;
            }
        }

        internal static double[] NaNArray(int n)
        {
            var a = new double[n];
            for (int i = 0; i < n; i++) a[i] = double.NaN;
            return a;
        }
    }

    /// <summary>
    /// Everything recorded for one game + track/stage + car: run history, bests, leaderboard.
    /// Stats are always derived from <see cref="Runs"/> so corrections stay consistent.
    /// </summary>
    public sealed class ComboState
    {
        private readonly Dictionary<string, DriverStats> _stats = new Dictionary<string, DriverStats>();

        public ComboState(string key, RunKind kind, int segmentCount, bool gameSectors)
        {
            Key = key;
            Kind = kind;
            SegmentCount = Math.Max(1, segmentCount);
            GameSectors = gameSectors;
            SessionBestSegments = DriverStats.NaNArray(SegmentCount);
            SessionBestSegmentHolders = new string?[SegmentCount];
        }

        public string Key { get; }
        public string GameName { get; set; } = "";
        public string TrackId { get; set; } = "";
        public string TrackName { get; set; } = "";
        public string CarId { get; set; } = "";
        public string CarName { get; set; } = "";
        public double TrackLengthM { get; set; }
        public RunKind Kind { get; }
        public int SegmentCount { get; private set; }
        /// <summary>True when segment changes come from the game's sector index rather than distance.</summary>
        public bool GameSectors { get; private set; }

        public List<RunRecord> Runs { get; } = new List<RunRecord>();
        public RunRecord? SessionBest { get; private set; }
        public double[] SessionBestSegments { get; private set; }
        public string?[] SessionBestSegmentHolders { get; private set; }
        public int NextRunNumber { get; set; } = 1;

        public IEnumerable<DriverStats> AllStats => _stats.Values;

        public DriverStats Stats(string driverId)
        {
            if (!_stats.TryGetValue(driverId, out var s))
            {
                s = new DriverStats(driverId, SegmentCount);
                _stats[driverId] = s;
            }
            return s;
        }

        /// <summary>Segment boundaries as progress fractions, for distance-based segments.</summary>
        public double Boundary(int index) => (index + 1) / (double)SegmentCount;

        /// <summary>Changes segment layout. Only allowed before any run is recorded.</summary>
        public bool TryReconfigure(int segmentCount, bool gameSectors)
        {
            if (Runs.Count > 0) return false;
            SegmentCount = Math.Max(1, segmentCount);
            GameSectors = gameSectors;
            _stats.Clear();
            Rebuild();
            return true;
        }

        public void Add(RunRecord run)
        {
            Runs.Add(run);
            Rebuild();
            TrimTraces();
        }

        public void Clear()
        {
            Runs.Clear();
            _stats.Clear();
            Rebuild();
        }

        public void Rebuild()
        {
            foreach (var s in _stats.Values)
            {
                s.Best = null;
                s.Last = null;
                s.Runs = 0;
                s.ValidRuns = 0;
                s.BestSegments = DriverStats.NaNArray(SegmentCount);
            }
            SessionBest = null;
            SessionBestSegments = DriverStats.NaNArray(SegmentCount);
            SessionBestSegmentHolders = new string?[SegmentCount];

            foreach (var run in Runs)
            {
                var st = Stats(run.DriverId);
                if (run.Completed)
                {
                    st.Runs++;
                    st.Last = run;
                    if (run.CountsForRecords)
                    {
                        st.ValidRuns++;
                        if (st.Best == null || run.Time < st.Best.Time) st.Best = run;
                        if (SessionBest == null || run.Time < SessionBest.Time) SessionBest = run;
                    }
                }

                int n = Math.Min(SegmentCount, Math.Min(run.SegmentTimes.Length, run.SegmentValid.Length));
                for (int k = 0; k < n; k++)
                {
                    double t = run.SegmentTimes[k];
                    if (!run.SegmentValid[k] || double.IsNaN(t)) continue;
                    if (double.IsNaN(st.BestSegments[k]) || t < st.BestSegments[k]) st.BestSegments[k] = t;
                    if (double.IsNaN(SessionBestSegments[k]) || t < SessionBestSegments[k])
                    {
                        SessionBestSegments[k] = t;
                        SessionBestSegmentHolders[k] = run.DriverId;
                    }
                }
            }
        }

        /// <summary>Purple / green / yellow for a valid completed run, judged against the runs before it.</summary>
        public SegmentResult ClassifyAgainstEarlier(RunRecord record, CompareMode mode)
        {
            double sb = double.NaN, pb = double.NaN, prev = double.NaN;
            foreach (var r in Runs)
            {
                if (ReferenceEquals(r, record)) break;
                if (!r.Completed) continue;
                if (r.DriverId == record.DriverId) prev = r.Time;
                if (!r.CountsForRecords) continue;
                if (double.IsNaN(sb) || r.Time < sb) sb = r.Time;
                if (r.DriverId == record.DriverId && (double.IsNaN(pb) || r.Time < pb)) pb = r.Time;
            }
            if (double.IsNaN(sb) || record.Time < sb) return SegmentResult.SessionBest;
            double cmp = mode == CompareMode.PersonalBest ? pb : prev;
            return double.IsNaN(cmp) || record.Time < cmp ? SegmentResult.PersonalBest : SegmentResult.Slower;
        }

        /// <summary>Theoretical best across everyone (sum of session-best segments).</summary>
        public double SessionTheoreticalBest
        {
            get
            {
                double sum = 0;
                foreach (var t in SessionBestSegments)
                {
                    if (double.IsNaN(t)) return double.NaN;
                    sum += t;
                }
                return SessionBestSegments.Length == 0 ? double.NaN : sum;
            }
        }

        /// <summary>Drops telemetry traces except for best runs and the latest run, to bound memory.</summary>
        private void TrimTraces()
        {
            var keep = new HashSet<RunRecord>(_stats.Values.Where(s => s.Best != null).Select(s => s.Best!));
            if (Runs.Count > 0) keep.Add(Runs[Runs.Count - 1]);
            foreach (var r in Runs)
            {
                if (keep.Contains(r)) continue;
                r.Trace = null;
                r.Reference = null;
            }
        }
    }
}
