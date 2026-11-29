using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Serialization;
using RaceHub.Core.Drivers;
using RaceHub.Core.Events;
using RaceHub.Core.Telemetry;
using RaceHub.Core.Timing;
using static RaceHub.Core.Util.MathUtil;

namespace RaceHub.Core.Protocol
{
    public static class Json
    {
        public static readonly JsonSerializerSettings Settings = new JsonSerializerSettings
        {
            ContractResolver = new CamelCasePropertyNamesContractResolver(),
            NullValueHandling = NullValueHandling.Ignore,
            Converters = { new StringEnumConverter(new CamelCaseNamingStrategy()) },
            Formatting = Formatting.None,
        };

        public static string Serialize(object value) => JsonConvert.SerializeObject(value, Settings);
    }

    // ---------------------------------------------------------------- DTOs (wire format)

    public sealed class TelemetryDto
    {
        public string Type => "telemetry";
        public long Ts { get; set; }
        public double? Thr { get; set; }
        public double? Brk { get; set; }
        public double? Clu { get; set; }
        public double? Steer { get; set; }
        public double? Spd { get; set; }
        public int Gear { get; set; }
        public double? Rpm { get; set; }
        public double? RpmMax { get; set; }
        public double? Pct { get; set; }
        /// <summary>Elapsed time of the run in progress.</summary>
        public double? Time { get; set; }
        public int Seg { get; set; }
        [JsonProperty("dPB")]
        public double? DPB { get; set; }
        public double? DLead { get; set; }
        public bool Valid { get; set; }
        public int Resets { get; set; }
        public double? X { get; set; }
        public double? Z { get; set; }
        public bool Pit { get; set; }
        public bool Lim { get; set; }
        public double? GLat { get; set; }
        public double? GLong { get; set; }
    }

    public sealed class SegmentDto
    {
        public int Index { get; set; }
        public double? Time { get; set; }
        public SegmentResult Result { get; set; }
        public double? DeltaPB { get; set; }
        public double? DeltaSB { get; set; }
        /// <summary>The active driver's best for this segment.</summary>
        public double? Pb { get; set; }
        /// <summary>Session best for this segment.</summary>
        public double? Sb { get; set; }
        public string? SbHolder { get; set; }
    }

    public sealed class RunSegmentDto
    {
        public double? Time { get; set; }
        public SegmentResult Result { get; set; }
    }

    public sealed class RunDto
    {
        public int Number { get; set; }
        public string DriverId { get; set; } = "";
        public RunKind Kind { get; set; }
        public bool Completed { get; set; }
        public double? Time { get; set; }
        public bool Valid { get; set; }
        public string? InvalidReason { get; set; }
        public SegmentResult Result { get; set; }
        public int Resets { get; set; }
        public List<RunSegmentDto> Segments { get; set; } = new List<RunSegmentDto>();
        public string At { get; set; } = "";
    }

    public sealed class BestDto
    {
        public double? Time { get; set; }
        public string? DriverId { get; set; }
        public int? RunNumber { get; set; }
    }

    public sealed class TimingDto
    {
        public string Type => "timing";
        public RunKind Kind { get; set; }
        public RunPhase Phase { get; set; }
        public string SegmentLabel { get; set; } = "S";
        public int SegmentCount { get; set; }
        public int? RunNumber { get; set; }
        public string? DriverId { get; set; }
        public double? Elapsed { get; set; }
        public int CurrentSegment { get; set; }
        public bool Valid { get; set; } = true;
        public string? InvalidReason { get; set; }
        public bool InPit { get; set; }
        public int Resets { get; set; }
        public List<SegmentDto> Segments { get; set; } = new List<SegmentDto>();
        public RunDto? Last { get; set; }
        public BestDto? PersonalBest { get; set; }
        public BestDto? SessionBest { get; set; }
        public double? TheoreticalBest { get; set; }
        public double? SessionTheoreticalBest { get; set; }
    }

    public sealed class LeaderboardRowDto
    {
        public int? Pos { get; set; }
        public string DriverId { get; set; } = "";
        public double? Best { get; set; }
        public double? Gap { get; set; }
        public double? Interval { get; set; }
        public double? Last { get; set; }
        public SegmentResult LastResult { get; set; }
        public bool LastValid { get; set; }
        public int Runs { get; set; }
        public int ValidRuns { get; set; }
        public double? Theoretical { get; set; }
        public int? BestRunNumber { get; set; }
        /// <summary>Best segment times, with whether each is the session best.</summary>
        public List<LeaderboardSegmentDto> Segments { get; set; } = new List<LeaderboardSegmentDto>();
    }

    public sealed class LeaderboardSegmentDto
    {
        public double? Time { get; set; }
        public bool Sb { get; set; }
    }

    public sealed class LeaderboardDto
    {
        public string Type => "leaderboard";
        public RunKind Kind { get; set; }
        public List<LeaderboardRowDto> Rows { get; set; } = new List<LeaderboardRowDto>();
    }

    public sealed class SessionDto
    {
        public string Type => "session";
        public string Game { get; set; } = "";
        public string TrackId { get; set; } = "";
        public string TrackName { get; set; } = "";
        public string CarId { get; set; } = "";
        public string CarName { get; set; } = "";
        public RunKind Kind { get; set; }
        public string ComboKey { get; set; } = "";
        public double? TrackLengthM { get; set; }
        public int SegmentCount { get; set; }
        public bool GameSectors { get; set; }
        public bool HasData { get; set; }
    }

    public sealed class DriverDto
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Code { get; set; } = "";
        public string Color { get; set; } = "";
    }

    public sealed class DriversDto
    {
        public string Type => "drivers";
        public string? ActiveDriverId { get; set; }
        public List<DriverDto> Drivers { get; set; } = new List<DriverDto>();
    }

    public sealed class HistoryDto
    {
        public string Type => "history";
        public List<RunDto> Runs { get; set; } = new List<RunDto>();
    }

    public sealed class EventDto
    {
        public string Type => "event";
        public string Name { get; set; } = "";
        public long Ts { get; set; }
        public RunKind Kind { get; set; }
        public int RunNumber { get; set; }
        public string? DriverId { get; set; }
        public int? Segment { get; set; }
        public double? Time { get; set; }
        public SegmentResult Result { get; set; }
        public double? DeltaPB { get; set; }
        public double? DeltaSB { get; set; }
        public string? PreviousHolderId { get; set; }
        public string? Reason { get; set; }
        public double? Value { get; set; }
    }

    public sealed class ServerInfoDto
    {
        public string Version { get; set; } = "";
        public List<string> Urls { get; set; } = new List<string>();
        public string Source { get; set; } = "";
    }

    public sealed class SnapshotDto
    {
        public string Type => "snapshot";
        public ServerInfoDto Server { get; set; } = new ServerInfoDto();
        public SessionDto Session { get; set; } = new SessionDto();
        public DriversDto Drivers { get; set; } = new DriversDto();
        public TimingDto Timing { get; set; } = new TimingDto();
        public LeaderboardDto Leaderboard { get; set; } = new LeaderboardDto();
        public HistoryDto History { get; set; } = new HistoryDto();
    }

    // ---------------------------------------------------------------- builders

    public static class MessageBuilder
    {
        public static long UnixMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        public static TelemetryDto Telemetry(TelemetrySample s, RunEngine engine)
        {
            var run = engine.Current;
            return new TelemetryDto
            {
                Ts = UnixMs(),
                Thr = R(s.Throttle),
                Brk = R(s.Brake),
                Clu = R(s.Clutch),
                Steer = R(s.Steering),
                Spd = R(s.SpeedKmh, 1),
                Gear = s.Gear,
                Rpm = R(s.Rpm, 0),
                RpmMax = R(s.MaxRpm, 0),
                Pct = s.HasTrackPct ? R(s.TrackPct, 5) : null,
                Time = run != null ? R(run.Elapsed) : null,
                Seg = run?.SegmentIndex ?? 0,
                DPB = R(engine.DeltaToPersonalBest),
                DLead = R(engine.DeltaToLeader),
                Valid = run?.CountsSoFar ?? true,
                Resets = run?.Resets ?? 0,
                X = s.HasWorldPosition ? R(s.WorldX, 1) : null,
                Z = s.HasWorldPosition ? R(s.WorldZ, 1) : null,
                Pit = s.InPitLane,
                Lim = s.PitLimiter,
                GLat = R(s.GLat, 2),
                GLong = R(s.GLong, 2),
            };
        }

        public static SessionDto Session(RunEngine engine)
        {
            var c = engine.Combo;
            if (c == null) return new SessionDto { HasData = false };
            return new SessionDto
            {
                HasData = true,
                Game = c.GameName,
                TrackId = c.TrackId,
                TrackName = c.TrackName,
                CarId = c.CarId,
                CarName = c.CarName,
                Kind = c.Kind,
                ComboKey = c.Key,
                TrackLengthM = c.TrackLengthM > 0 ? R(c.TrackLengthM, 0) : null,
                SegmentCount = c.SegmentCount,
                GameSectors = c.GameSectors,
            };
        }

        public static DriversDto Drivers(DriverRoster roster) => new DriversDto
        {
            ActiveDriverId = roster.ActiveDriverId,
            Drivers = roster.All.Select(d => new DriverDto { Id = d.Id, Name = d.Name, Code = d.Code, Color = d.Color }).ToList(),
        };

        public static RunDto Run(RunRecord r) => new RunDto
        {
            Number = r.Number,
            DriverId = r.DriverId,
            Kind = r.Kind,
            Completed = r.Completed,
            Time = R(r.Time),
            Valid = r.Valid,
            InvalidReason = r.InvalidReason,
            Result = r.Result,
            Resets = r.Resets,
            Segments = r.SegmentTimes.Select((t, i) => new RunSegmentDto
            {
                Time = R(t),
                Result = i < r.SegmentResults.Length ? r.SegmentResults[i] : SegmentResult.None,
            }).ToList(),
            At = r.CompletedAtUtc.ToString("o"),
        };

        public static TimingDto Timing(RunEngine engine, DriverRoster roster)
        {
            var c = engine.Combo;
            var run = engine.Current;
            var dto = new TimingDto { Phase = engine.Phase };
            if (c == null) return dto;

            string? driverId = run?.DriverId ?? roster.ActiveDriverId;
            var stats = driverId != null ? c.Stats(driverId) : null;

            dto.Kind = c.Kind;
            dto.SegmentLabel = c.Kind == RunKind.Stage ? "SPLIT" : "S";
            dto.SegmentCount = c.SegmentCount;
            dto.RunNumber = run?.Number;
            dto.DriverId = driverId;
            dto.Elapsed = run != null ? R(run.Elapsed) : null;
            dto.CurrentSegment = run?.SegmentIndex ?? 0;
            dto.Valid = run?.CountsSoFar ?? true;
            dto.InvalidReason = run?.InvalidReason ?? (run != null && run.VisitedPit ? "pit lane" : null);
            dto.InPit = engine.LastSample?.InPitLane ?? false;
            dto.Resets = run?.Resets ?? 0;

            for (int k = 0; k < c.SegmentCount; k++)
            {
                double t = run != null && k < run.SegmentTimes.Length ? run.SegmentTimes[k] : double.NaN;
                double pb = stats != null && k < stats.BestSegments.Length ? stats.BestSegments[k] : double.NaN;
                double sb = k < c.SessionBestSegments.Length ? c.SessionBestSegments[k] : double.NaN;
                dto.Segments.Add(new SegmentDto
                {
                    Index = k,
                    Time = R(t),
                    Result = run != null && k < run.SegmentResults.Length ? run.SegmentResults[k] : SegmentResult.None,
                    Pb = R(pb),
                    Sb = R(sb),
                    SbHolder = k < c.SessionBestSegmentHolders.Length ? c.SessionBestSegmentHolders[k] : null,
                });
            }

            // Last completed run: prefer the active driver's, else whoever ran last.
            var last = engine.LastCompleted;
            if (last != null) dto.Last = Run(last);

            if (stats?.Best != null) dto.PersonalBest = new BestDto { Time = R(stats.Best.Time), DriverId = stats.DriverId, RunNumber = stats.Best.Number };
            if (c.SessionBest != null) dto.SessionBest = new BestDto { Time = R(c.SessionBest.Time), DriverId = c.SessionBest.DriverId, RunNumber = c.SessionBest.Number };
            dto.TheoreticalBest = stats != null ? R(stats.TheoreticalBest) : null;
            dto.SessionTheoreticalBest = R(c.SessionTheoreticalBest);
            return dto;
        }

        public static LeaderboardDto Leaderboard(RunEngine engine, DriverRoster roster)
        {
            var c = engine.Combo;
            var dto = new LeaderboardDto();
            if (c == null) return dto;
            dto.Kind = c.Kind;

            var ids = new List<string>(roster.All.Select(d => d.Id));
            foreach (var s in c.AllStats)
                if (!ids.Contains(s.DriverId) && (s.Runs > 0 || s.Best != null)) ids.Add(s.DriverId);

            var rows = ids.Select(id =>
            {
                var s = c.Stats(id);
                return new LeaderboardRowDto
                {
                    DriverId = id,
                    Best = s.Best != null ? R(s.Best.Time) : null,
                    BestRunNumber = s.Best?.Number,
                    Last = s.Last != null ? R(s.Last.Time) : null,
                    LastResult = s.Last?.Result ?? SegmentResult.None,
                    LastValid = s.Last?.Valid ?? false,
                    Runs = s.Runs,
                    ValidRuns = s.ValidRuns,
                    Theoretical = R(s.TheoreticalBest),
                    Segments = s.BestSegments.Select((t, k) => new LeaderboardSegmentDto
                    {
                        Time = R(t),
                        Sb = !double.IsNaN(t) && k < c.SessionBestSegmentHolders.Length && c.SessionBestSegmentHolders[k] == id,
                    }).ToList(),
                };
            })
            .OrderBy(r => r.Best.HasValue ? 0 : 1)
            .ThenBy(r => r.Best ?? double.MaxValue)
            .ThenBy(r => ids.IndexOf(r.DriverId))
            .ToList();

            double? leader = rows.FirstOrDefault()?.Best;
            double? previous = null;
            int pos = 0;
            foreach (var r in rows)
            {
                if (r.Best.HasValue)
                {
                    r.Pos = ++pos;
                    r.Gap = leader.HasValue && pos > 1 ? R(r.Best.Value - leader.Value) : null;
                    r.Interval = previous.HasValue ? R(r.Best.Value - previous.Value) : null;
                    previous = r.Best;
                }
            }
            dto.Rows = rows;
            return dto;
        }

        public static HistoryDto History(RunEngine engine, int max = 40)
        {
            var c = engine.Combo;
            var dto = new HistoryDto();
            if (c == null) return dto;
            dto.Runs = c.Runs.Where(r => r.Completed).Reverse().Take(max).Select(Run).ToList();
            return dto;
        }

        public static EventDto Event(RaceEvent e) => new EventDto
        {
            Name = CamelCase(e.Type.ToString()),
            Ts = UnixMs(),
            Kind = e.Kind,
            RunNumber = e.RunNumber,
            DriverId = e.DriverId,
            Segment = e.Segment,
            Time = R(e.Time),
            Result = e.Result,
            DeltaPB = R(e.DeltaToPersonalBest),
            DeltaSB = R(e.DeltaToSessionBest),
            PreviousHolderId = e.PreviousHolderId,
            Reason = e.Reason,
            Value = e.Value,
        };

        private static string CamelCase(string s) => s.Length == 0 ? s : char.ToLowerInvariant(s[0]) + s.Substring(1);
    }
}
