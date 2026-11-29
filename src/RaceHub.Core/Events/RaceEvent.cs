using RaceHub.Core.Timing;

namespace RaceHub.Core.Events
{
    public enum RaceEventType
    {
        RunStarted,
        SegmentCompleted,
        RunCompleted,
        PersonalBest,
        SessionRecord,
        RunInvalidated,
        RunAborted,
        CarReset,
        BigImpact,
        DriverChanged,
        PitEntry,
        PitExit,
        TrackChanged,
        SessionReset,
        FlagChanged,
    }

    /// <summary>
    /// Something worth reacting to: drives on-screen banners now and WLED effects later.
    /// Optional fields are null when they don't apply.
    /// </summary>
    public sealed class RaceEvent
    {
        public RaceEventType Type { get; set; }
        public double Timestamp { get; set; }
        public RunKind Kind { get; set; }
        public int RunNumber { get; set; }

        public string? DriverId { get; set; }

        /// <summary>0-based segment index for SegmentCompleted.</summary>
        public int? Segment { get; set; }
        /// <summary>Segment or run time in seconds.</summary>
        public double? Time { get; set; }
        public SegmentResult Result { get; set; }
        /// <summary>Time minus the previous personal best (negative = faster).</summary>
        public double? DeltaToPersonalBest { get; set; }
        /// <summary>Time minus the previous session best (negative = faster).</summary>
        public double? DeltaToSessionBest { get; set; }
        /// <summary>Previous holder, for SessionRecord.</summary>
        public string? PreviousHolderId { get; set; }
        /// <summary>Why a run was aborted/invalidated, or other context.</summary>
        public string? Reason { get; set; }
        /// <summary>Peak G for BigImpact.</summary>
        public double? Value { get; set; }

        public override string ToString() => $"{Type} run={RunNumber} seg={Segment} t={Time:0.000} {Result} {Reason}";
    }
}
