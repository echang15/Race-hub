using System.Collections.Generic;
using RaceHub.Core.Drivers;

namespace RaceHub.Core
{
    /// <summary>
    /// Everything the user can change, saved by SimHub between sessions (SimHub's
    /// ReadCommonSettings/SaveCommonSettings serialize this as JSON). Keep it a plain object.
    /// </summary>
    public sealed class RaceHubSettings
    {
        public int Port { get; set; } = 8899;
        public int TelemetryHz { get; set; } = 60;

        public List<Driver> Drivers { get; set; } = new List<Driver>();
        public string? ActiveDriverId { get; set; }

        /// <summary>"auto", "circuit" or "stage".</summary>
        public string RunKind { get; set; } = "auto";
        public int CircuitSegments { get; set; } = 3;
        public int StageSplits { get; set; } = 4;
        public bool ComparePreviousRun { get; set; }

        public bool RecordTelemetry { get; set; }
        public bool DemoMode { get; set; }
        /// <summary>"circuit" or "stage".</summary>
        public string DemoKind { get; set; } = "circuit";

        /// <summary>SimHub property paths tried for steering, first match wins.</summary>
        public List<string> SteeringPaths { get; set; } = new List<string>
        {
            "DataCorePlugin.GameRawData.mSteering",
            "DataCorePlugin.GameRawData.Physics.SteerAngle",
            "DataCorePlugin.GameRawData.Telemetry.mUnfilteredSteering",
        };

        /// <summary>Clamps values loaded from an old or hand-edited settings file.</summary>
        public void Normalize()
        {
            if (Port < 1024 || Port > 65535) Port = 8899;
            if (TelemetryHz < 5 || TelemetryHz > 120) TelemetryHz = 60;
            if (CircuitSegments < 1 || CircuitSegments > 12) CircuitSegments = 3;
            if (StageSplits < 1 || StageSplits > 12) StageSplits = 4;
            if (RunKind != "circuit" && RunKind != "stage") RunKind = "auto";
            if (DemoKind != "stage") DemoKind = "circuit";
            Drivers ??= new List<Driver>();
            SteeringPaths ??= new List<string>();
        }
    }
}
