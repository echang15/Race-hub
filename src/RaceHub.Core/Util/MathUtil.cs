using System;

namespace RaceHub.Core.Util
{
    public static class MathUtil
    {
        public static double Clamp(double v, double min, double max) => v < min ? min : (v > max ? max : v);
        public static double Clamp01(double v) => Clamp(v, 0, 1);
        public static double Lerp(double a, double b, double t) => a + (b - a) * t;
        public static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        /// <summary>Rounds for compact JSON; returns null for NaN/Infinity so JSON stays valid.</summary>
        public static double? R(double v, int decimals = 3) => IsFinite(v) ? Math.Round(v, decimals) : (double?)null;
        public static double? R(double? v, int decimals = 3) => v.HasValue ? R(v.Value, decimals) : null;
    }
}
