using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using RaceHub.Core.Telemetry;

namespace RaceHub.Core.Adapters
{
    /// <summary>Game-level flags the SimHub adapter passes alongside the per-frame data object.</summary>
    public struct GameState
    {
        public bool Running;
        public bool Paused;
        public string GameName;
    }

    public enum RunKindSetting
    {
        Auto,
        Circuit,
        Stage,
    }

    /// <summary>
    /// Converts SimHub's normalized game data (the <c>GameData.NewData</c> object) into a
    /// <see cref="TelemetrySample"/>. Properties are looked up by name at runtime, with fallbacks, so a
    /// property a game doesn't provide (or a SimHub version names differently) just reads as "unknown"
    /// instead of breaking the build or the plugin. This class has no SimHub dependency and is tested
    /// with look-alike objects.
    /// </summary>
    public sealed class StatusDataReader
    {
        private readonly Dictionary<string, Func<object, object?>?> _getters = new Dictionary<string, Func<object, object?>?>();
        private readonly Dictionary<string, int> _lookupMisses = new Dictionary<string, int>();
        private bool _pctIsPercent;
        private string _lastGame = "";

        public RunKindSetting KindSetting { get; set; } = RunKindSetting.Auto;

        /// <summary>
        /// Extra SimHub property paths tried for steering (-1..1), first match wins. Game raw data
        /// differs per sim; recordings include a property survey to confirm these.
        /// </summary>
        public List<string> SteeringPaths { get; set; } = new List<string>
        {
            "DataCorePlugin.GameRawData.mSteering",
            "DataCorePlugin.GameRawData.Physics.SteerAngle",
            "DataCorePlugin.GameRawData.Telemetry.mUnfilteredSteering",
        };

        /// <summary>SimHub reports accelerations in m/s²; divide to get g. Settable if a game differs.</summary>
        public double AccelerationToG { get; set; } = 1 / 9.80665;

        public TelemetrySample Read(GameState game, object? data, double timestamp, Func<string, object?>? propertyLookup = null)
        {
            var s = new TelemetrySample
            {
                Timestamp = timestamp,
                GameName = game.GameName ?? "",
                GameRunning = game.Running && data != null,
                IsPaused = game.Paused,
            };
            if (s.GameName != _lastGame)
            {
                _lastGame = s.GameName;
                _pctIsPercent = false;
                _lookupMisses.Clear();
            }
            if (data == null) return s;

            // Identity
            string trackId = Str(data, "TrackId", "TrackCode", "TrackName");
            string trackName = Str(data, "TrackName", "TrackId");
            string trackConfig = Str(data, "TrackConfig", "TrackLayout");
            if (trackConfig.Length > 0)
            {
                if (trackId.IndexOf(trackConfig, StringComparison.OrdinalIgnoreCase) < 0) trackId += "|" + trackConfig;
                if (trackName.IndexOf(trackConfig, StringComparison.OrdinalIgnoreCase) < 0) trackName += " " + trackConfig;
            }
            s.TrackId = trackId;
            s.TrackName = trackName;
            s.CarId = Str(data, "CarId", "CarModel");
            s.CarName = Str(data, "CarModel", "CarId");
            double len = Num(data, "TrackLength");
            s.TrackLengthM = len > 0 ? len : 0;
            s.KindHint = DetectKind(s.GameName);

            // Inputs (SimHub reports 0..100)
            s.Throttle = Pedal(Num(data, "Throttle"));
            s.Brake = Pedal(Num(data, "Brake"));
            s.Clutch = Pedal(Num(data, "Clutch"));
            s.Steering = ReadSteering(propertyLookup);

            // Car
            s.SpeedKmh = Finite(Num(data, "SpeedKmh"));
            s.Gear = ParseGear(Get(data, "Gear"));
            s.Rpm = Finite(Num(data, "Rpms", "Rpm"));
            s.MaxRpm = Finite(Num(data, "MaxRpm", "CarSettings_MaxRPM"));
            s.GLat = Finite(Num(data, "AccelerationSway")) * AccelerationToG;
            s.GLong = Finite(Num(data, "AccelerationSurge")) * AccelerationToG;
            s.GVert = Finite(Num(data, "AccelerationHeave")) * AccelerationToG;

            // Position
            double pct = Num(data, "TrackPositionPercent");
            if (!double.IsNaN(pct))
            {
                if (pct > 1.0001) _pctIsPercent = true;
                if (_pctIsPercent) pct /= 100.0;
                s.TrackPct = pct < 0 ? 0 : (pct > 1 ? 1 : pct);
            }
            ReadCoordinates(data, s);

            // Timing
            double laps = Num(data, "CompletedLaps");
            s.CompletedLaps = double.IsNaN(laps) ? -1 : (int)laps;
            s.CurrentLapTime = NonNegative(Num(data, "CurrentLapTime"));
            s.LastLapTime = NonNegative(Num(data, "LastLapTime"));
            double sector = Num(data, "CurrentSectorIndex", "CurrentSector");
            double sectors = Num(data, "SectorsCount", "SectorCount");
            s.CurrentSector = double.IsNaN(sector) ? 0 : (int)sector;
            s.SectorCount = double.IsNaN(sectors) ? 0 : (int)sectors;

            bool? invalidated = Bool(data, "LapInvalidated", "IsLapInvalidated");
            bool? valid = Bool(data, "IsLapValid");
            if (invalidated == true) s.LapValid = false;
            else if (valid.HasValue) s.LapValid = valid;
            else if (invalidated == false) s.LapValid = true;

            s.InPitLane = Bool(data, "IsInPitLane") ?? false;
            s.InPit = Bool(data, "IsInPit") ?? false;
            if (s.InPit) s.InPitLane = true;
            s.PitLimiter = Bool(data, "PitLimiterOn") ?? false;

            var flags = RaceFlags.None;
            if (Bool(data, "Flag_Green") == true) flags |= RaceFlags.Green;
            if (Bool(data, "Flag_Yellow") == true) flags |= RaceFlags.Yellow;
            if (Bool(data, "Flag_Blue") == true) flags |= RaceFlags.Blue;
            if (Bool(data, "Flag_White") == true) flags |= RaceFlags.White;
            if (Bool(data, "Flag_Checkered") == true) flags |= RaceFlags.Checkered;
            if (Bool(data, "Flag_Black") == true) flags |= RaceFlags.Black;
            s.Flags = flags;
            return s;
        }

        public RunKindHint DetectKind(string gameName)
        {
            switch (KindSetting)
            {
                case RunKindSetting.Circuit: return RunKindHint.Circuit;
                case RunKindSetting.Stage: return RunKindHint.Stage;
            }
            var g = gameName ?? "";
            if (g.IndexOf("rally", StringComparison.OrdinalIgnoreCase) >= 0) return RunKindHint.Stage;
            if (g.IndexOf("wrc", StringComparison.OrdinalIgnoreCase) >= 0) return RunKindHint.Stage;
            if (g.Equals("RBR", StringComparison.OrdinalIgnoreCase)) return RunKindHint.Stage;
            return RunKindHint.Circuit;
        }

        /// <summary>
        /// A survey of every simple public property on the data object (name → value), written into
        /// recordings so we can see exactly what a game reports through SimHub.
        /// </summary>
        public static SortedDictionary<string, object?> Probe(object? data, Func<string, object?>? propertyLookup = null, IEnumerable<string>? extraPaths = null)
        {
            var result = new SortedDictionary<string, object?>(StringComparer.Ordinal);
            if (data != null)
            {
                foreach (var p in data.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (p.GetIndexParameters().Length > 0) continue;
                    object? v;
                    try { v = p.GetValue(data, null); }
                    catch { continue; }
                    var simple = Simplify(v);
                    if (simple != null || v == null) result[p.Name] = simple;
                }
            }
            if (propertyLookup != null && extraPaths != null)
            {
                foreach (var path in extraPaths)
                {
                    try { result["@" + path] = Simplify(propertyLookup(path)); }
                    catch { result["@" + path] = null; }
                }
            }
            return result;
        }

        private static object? Simplify(object? v)
        {
            switch (v)
            {
                case null: return null;
                case string str: return str.Length > 200 ? str.Substring(0, 200) : str;
                case bool b: return b;
                case TimeSpan ts: return Math.Round(ts.TotalSeconds, 4);
                case double d: return double.IsNaN(d) || double.IsInfinity(d) ? (object?)null : Math.Round(d, 5);
                case float f: return float.IsNaN(f) || float.IsInfinity(f) ? (object?)null : Math.Round(f, 5);
                case Enum e: return e.ToString();
                case IConvertible c when v.GetType().IsPrimitive: return Convert.ToDouble(c, CultureInfo.InvariantCulture);
                case IList list when list.Count <= 8:
                    var arr = new List<object?>();
                    foreach (var item in list)
                    {
                        var s = Simplify(item);
                        if (s is string || s is double || s is bool || s == null) arr.Add(s);
                        else return null;
                    }
                    return arr;
                default: return null;
            }
        }

        // ------------------------------------------------------------------ lookups

        private double ReadSteering(Func<string, object?>? lookup)
        {
            if (lookup == null) return 0;
            foreach (var path in SteeringPaths)
            {
                if (_lookupMisses.TryGetValue(path, out var misses) && misses > 300) continue;
                object? v;
                try { v = lookup(path); }
                catch { v = null; }
                double d = ToDouble(v);
                if (double.IsNaN(d))
                {
                    _lookupMisses[path] = (misses) + 1;
                    continue;
                }
                _lookupMisses[path] = 0;
                if (Math.Abs(d) > 1.5) d /= 450.0; // degrees of wheel rotation, roughly -> -1..1
                return d < -1 ? -1 : (d > 1 ? 1 : d);
            }
            return 0;
        }

        private void ReadCoordinates(object data, TelemetrySample s)
        {
            var coords = Get(data, "CarCoordinates");
            if (coords is IList list && list.Count >= 3)
            {
                double x = ToDouble(list[0]), y = ToDouble(list[1]), z = ToDouble(list[2]);
                if (!double.IsNaN(x) && !double.IsNaN(z) && !(x == 0 && y == 0 && z == 0))
                {
                    s.HasWorldPosition = true;
                    s.WorldX = x;
                    s.WorldY = double.IsNaN(y) ? 0 : y;
                    s.WorldZ = z;
                }
            }
        }

        private object? Get(object obj, string name)
        {
            var type = obj.GetType();
            string key = type.FullName + "." + name;
            if (!_getters.TryGetValue(key, out var getter))
            {
                getter = null;
                var prop = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
                if (prop != null && prop.GetIndexParameters().Length == 0)
                {
                    getter = o => prop.GetValue(o, null);
                }
                else
                {
                    var field = type.GetField(name, BindingFlags.Public | BindingFlags.Instance);
                    if (field != null) getter = o => field.GetValue(o);
                }
                _getters[key] = getter;
            }
            if (getter == null) return null;
            try { return getter(obj); }
            catch { return null; }
        }

        private double Num(object obj, params string[] names)
        {
            foreach (var n in names)
            {
                var v = Get(obj, n);
                if (v == null) continue;
                double d = ToDouble(v);
                if (!double.IsNaN(d)) return d;
            }
            return double.NaN;
        }

        private bool? Bool(object obj, params string[] names)
        {
            foreach (var n in names)
            {
                var v = Get(obj, n);
                if (v == null) continue;
                if (v is bool b) return b;
                double d = ToDouble(v);
                if (!double.IsNaN(d)) return d != 0;
            }
            return null;
        }

        private string Str(object obj, params string[] names)
        {
            foreach (var n in names)
            {
                var v = Get(obj, n);
                var s = v?.ToString();
                if (!string.IsNullOrWhiteSpace(s)) return s!.Trim();
            }
            return "";
        }

        public static double ToDouble(object? v)
        {
            switch (v)
            {
                case null: return double.NaN;
                case double d: return d;
                case float f: return f;
                case int i: return i;
                case long l: return l;
                case short sh: return sh;
                case byte by: return by;
                case uint ui: return ui;
                case decimal m: return (double)m;
                case bool b: return b ? 1 : 0;
                case TimeSpan ts: return ts.TotalSeconds;
                case string str:
                    return double.TryParse(str, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : double.NaN;
                case IConvertible c:
                    try { return c.ToDouble(CultureInfo.InvariantCulture); }
                    catch { return double.NaN; }
                default: return double.NaN;
            }
        }

        public static int ParseGear(object? v)
        {
            if (v == null) return 0;
            var s = v.ToString()!.Trim();
            if (s.Length == 0) return 0;
            if (s.Equals("R", StringComparison.OrdinalIgnoreCase) || s == "-1") return -1;
            if (s.Equals("N", StringComparison.OrdinalIgnoreCase) || s == "0") return 0;
            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var g) ? g : 0;
        }

        private static double Pedal(double v) => double.IsNaN(v) ? 0 : (v < 0 ? 0 : (v > 100 ? 1 : v / 100.0));
        private static double Finite(double v) => double.IsNaN(v) || double.IsInfinity(v) ? 0 : v;
        private static double NonNegative(double v) => double.IsNaN(v) || v < 0 ? 0 : v;
    }
}
