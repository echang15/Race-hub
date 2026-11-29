using System;
using System.Collections.Generic;

namespace RaceHub.Core.Simulation
{
    /// <summary>Simple point-mass car model used to build speed profiles.</summary>
    public sealed class CarParams
    {
        public double TopSpeed { get; set; } = 72;          // m/s (~260 km/h)
        public double LateralGrip { get; set; } = 15.5;     // m/s² (~1.6 g)
        public double Traction { get; set; } = 7.0;         // m/s² max launch acceleration
        public double PowerPerMass { get; set; } = 230;     // W/kg
        public double Braking { get; set; } = 13.5;         // m/s²
        public double Drag { get; set; } = 0.0006;          // 1/m (deceleration = Drag * v²)
        public double MaxRpm { get; set; } = 8500;
        public double IdleRpm { get; set; } = 1100;
        /// <summary>Top speed in each gear, km/h.</summary>
        public double[] GearTopKmh { get; set; } = { 72, 108, 143, 178, 216, 262 };

        public double Accel(double v) => Math.Min(Traction, PowerPerMass / Math.Max(v, 1)) - Drag * v * v;
        public double Decel(double v) => Braking + Drag * v * v;

        public static CarParams Gt() => new CarParams();

        public static CarParams Rally() => new CarParams
        {
            TopSpeed = 52,
            LateralGrip = 10.5,
            Traction = 8.0,
            PowerPerMass = 190,
            Braking = 10.5,
            Drag = 0.0009,
            MaxRpm = 7800,
            IdleRpm = 1200,
            GearTopKmh = new double[] { 55, 80, 105, 130, 155, 180 },
        };
    }

    /// <summary>
    /// A synthetic road sampled every <see cref="Ds"/> metres: a closed circuit or an open rally stage.
    /// Both layouts are original, generated from control points through a Catmull-Rom spline.
    /// </summary>
    public sealed class SyntheticTrack
    {
        private SyntheticTrack(string id, string name, bool closed, double ds, double[] x, double[] z)
        {
            Id = id;
            Name = name;
            Closed = closed;
            Ds = ds;
            X = x;
            Z = z;
            int n = x.Length;
            Curvature = ComputeCurvature(x, z, ds, closed);
            Length = closed ? n * ds : (n - 1) * ds;
        }

        public string Id { get; }
        public string Name { get; }
        public bool Closed { get; }
        public double Ds { get; }
        public double Length { get; }
        public double[] X { get; }
        public double[] Z { get; }
        /// <summary>Signed curvature (1/m) per point, smoothed.</summary>
        public double[] Curvature { get; }
        public int Count => X.Length;

        /// <summary>The "Hub Ring": an original ~3.6 km circuit with a long main straight.</summary>
        public static SyntheticTrack Circuit(double targetLength = 3600)
        {
            var pts = new List<(double, double)>
            {
                (0, 0), (350, 0), (700, 0), (820, 50), (830, 160), (740, 215), (620, 215),
                (550, 280), (575, 380), (680, 440), (820, 470), (920, 570), (915, 710),
                (800, 790), (620, 770), (490, 690), (360, 705), (240, 790), (95, 770),
                (-35, 690), (-115, 560), (-135, 400), (-90, 270), (-150, 150), (-115, 45),
            };
            return Build("hub-ring", "Hub Ring", pts, true, targetLength);
        }

        /// <summary>An original forest-style rally stage generated from a seeded random walk.</summary>
        public static SyntheticTrack Stage(int seed = 7, double targetLength = 6000)
        {
            var rnd = new Random(seed);
            var pts = new List<(double, double)> { (0, 0) };
            double heading = 0;
            double baseHeading = rnd.NextDouble() * Math.PI * 2;
            heading = baseHeading;
            double x = 0, z = 0;
            for (int i = 0; i < 40; i++)
            {
                double turn = (rnd.NextDouble() - 0.5) * 2 * (rnd.NextDouble() < 0.15 ? 2.0 : 1.1);
                heading = heading * 0.75 + baseHeading * 0.25 + turn;
                double step = 110 + rnd.NextDouble() * 160;
                x += Math.Cos(heading) * step;
                z += Math.Sin(heading) * step;
                pts.Add((x, z));
            }
            return Build("forest-stage-" + seed, "Forest Stage " + seed, pts, false, targetLength);
        }

        private static SyntheticTrack Build(string id, string name, List<(double x, double z)> control, bool closed, double targetLength)
        {
            const double ds = 2.0;
            var dense = CatmullRom(control, closed, 40);
            double len = PolylineLength(dense, closed);
            double f = targetLength / len;
            for (int i = 0; i < dense.Count; i++) dense[i] = (dense[i].x * f, dense[i].z * f);
            var (rx, rz) = Resample(dense, closed, ds);
            return new SyntheticTrack(id, name, closed, ds, rx, rz);
        }

        public int IndexAt(double s)
        {
            int n = Count;
            int i = (int)Math.Floor(s / Ds);
            if (Closed) return ((i % n) + n) % n;
            return Math.Max(0, Math.Min(n - 1, i));
        }

        public (double x, double z) PositionAt(double s)
        {
            int n = Count;
            double u = s / Ds;
            int i = (int)Math.Floor(u);
            double f = u - i;
            int a, b;
            if (Closed) { a = ((i % n) + n) % n; b = (a + 1) % n; }
            else { a = Math.Max(0, Math.Min(n - 1, i)); b = Math.Min(n - 1, a + 1); if (i >= n - 1) f = 0; }
            return (X[a] + (X[b] - X[a]) * f, Z[a] + (Z[b] - Z[a]) * f);
        }

        public double CurvatureAt(double s) => Curvature[IndexAt(s)];

        /// <summary>
        /// Fastest speed (m/s) at each point for a car, with per-point grip multipliers (driver skill and
        /// randomness). Forward/backward passes respect acceleration and braking limits.
        /// </summary>
        public double[] SpeedProfile(CarParams car, double[] gripScale, bool standingStart)
        {
            int n = Count;
            var v = new double[n];
            for (int i = 0; i < n; i++)
            {
                double k = Math.Max(Math.Abs(Curvature[i]), 1e-5);
                v[i] = Math.Min(car.TopSpeed, Math.Sqrt(car.LateralGrip * gripScale[i] / k));
            }
            if (standingStart) v[0] = 0;

            int passes = Closed ? 3 : 1;
            for (int pass = 0; pass < passes; pass++)
            {
                for (int i = 0; i < (Closed ? n : n - 1); i++)
                {
                    int j = (i + 1) % n;
                    double lim = Math.Sqrt(v[i] * v[i] + 2 * Math.Max(0.1, car.Accel(v[i])) * Ds);
                    if (v[j] > lim) v[j] = lim;
                }
                for (int i = (Closed ? n - 1 : n - 2); i >= 0; i--)
                {
                    int j = (i + 1) % n;
                    double lim = Math.Sqrt(v[j] * v[j] + 2 * car.Decel(v[j]) * Ds);
                    if (v[i] > lim) v[i] = lim;
                }
                if (standingStart) v[0] = 0;
            }
            return v;
        }

        /// <summary>Lap/stage time for a speed profile (sum of ds / v).</summary>
        public double ProfileTime(double[] v)
        {
            double t = 0;
            int segs = Closed ? Count : Count - 1;
            for (int i = 0; i < segs; i++)
            {
                double a = v[i], b = v[(i + 1) % Count];
                double avg = Math.Max(0.5, (a + b) / 2);
                t += Ds / avg;
            }
            return t;
        }

        private static List<(double x, double z)> CatmullRom(List<(double x, double z)> p, bool closed, int perSeg)
        {
            var result = new List<(double, double)>();
            int n = p.Count;
            int segs = closed ? n : n - 1;
            (double x, double z) P(int i)
            {
                if (closed) return p[((i % n) + n) % n];
                return p[Math.Max(0, Math.Min(n - 1, i))];
            }
            for (int i = 0; i < segs; i++)
            {
                var p0 = P(i - 1); var p1 = P(i); var p2 = P(i + 1); var p3 = P(i + 2);
                for (int j = 0; j < perSeg; j++)
                {
                    double t = j / (double)perSeg, t2 = t * t, t3 = t2 * t;
                    double x = 0.5 * (2 * p1.x + (-p0.x + p2.x) * t + (2 * p0.x - 5 * p1.x + 4 * p2.x - p3.x) * t2 + (-p0.x + 3 * p1.x - 3 * p2.x + p3.x) * t3);
                    double z = 0.5 * (2 * p1.z + (-p0.z + p2.z) * t + (2 * p0.z - 5 * p1.z + 4 * p2.z - p3.z) * t2 + (-p0.z + 3 * p1.z - 3 * p2.z + p3.z) * t3);
                    result.Add((x, z));
                }
            }
            if (!closed) result.Add(p[n - 1]);
            return result;
        }

        private static double PolylineLength(List<(double x, double z)> pts, bool closed)
        {
            double len = 0;
            int segs = closed ? pts.Count : pts.Count - 1;
            for (int i = 0; i < segs; i++)
            {
                var a = pts[i]; var b = pts[(i + 1) % pts.Count];
                len += Math.Sqrt((b.x - a.x) * (b.x - a.x) + (b.z - a.z) * (b.z - a.z));
            }
            return len;
        }

        private static (double[] x, double[] z) Resample(List<(double x, double z)> pts, bool closed, double ds)
        {
            var xs = new List<double>();
            var zs = new List<double>();
            int segs = closed ? pts.Count : pts.Count - 1;
            double carry = 0;
            xs.Add(pts[0].x); zs.Add(pts[0].z);
            for (int i = 0; i < segs; i++)
            {
                var a = pts[i]; var b = pts[(i + 1) % pts.Count];
                double segLen = Math.Sqrt((b.x - a.x) * (b.x - a.x) + (b.z - a.z) * (b.z - a.z));
                double pos = ds - carry;
                while (pos <= segLen)
                {
                    double f = pos / segLen;
                    xs.Add(a.x + (b.x - a.x) * f);
                    zs.Add(a.z + (b.z - a.z) * f);
                    pos += ds;
                }
                carry = segLen - (pos - ds);
            }
            if (closed && xs.Count > 1)
            {
                // Drop a final point that sits on top of the start.
                double dx = xs[xs.Count - 1] - xs[0], dz = zs[zs.Count - 1] - zs[0];
                if (Math.Sqrt(dx * dx + dz * dz) < ds * 0.5) { xs.RemoveAt(xs.Count - 1); zs.RemoveAt(zs.Count - 1); }
            }
            return (xs.ToArray(), zs.ToArray());
        }

        private static double[] ComputeCurvature(double[] x, double[] z, double ds, bool closed)
        {
            int n = x.Length;
            var heading = new double[n];
            for (int i = 0; i < n; i++)
            {
                int j = closed ? (i + 1) % n : Math.Min(n - 1, i + 1);
                int k = closed ? i : Math.Min(i, n - 2);
                if (!closed && i == n - 1) { j = n - 1; k = n - 2; }
                heading[i] = Math.Atan2(z[j] - z[k], x[j] - x[k]);
            }
            var raw = new double[n];
            for (int i = 0; i < n; i++)
            {
                int j = closed ? (i + 1) % n : Math.Min(n - 1, i + 1);
                double d = heading[j] - heading[i];
                while (d > Math.PI) d -= 2 * Math.PI;
                while (d < -Math.PI) d += 2 * Math.PI;
                raw[i] = d / ds;
            }
            const int w = 8;
            var smooth = new double[n];
            for (int i = 0; i < n; i++)
            {
                double sum = 0; int cnt = 0;
                for (int o = -w; o <= w; o++)
                {
                    int idx = i + o;
                    if (closed) idx = ((idx % n) + n) % n;
                    else if (idx < 0 || idx >= n) continue;
                    sum += raw[idx]; cnt++;
                }
                smooth[i] = sum / cnt;
            }
            return smooth;
        }
    }
}
