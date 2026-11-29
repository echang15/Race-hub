using RaceHub.Core.Telemetry;

namespace RaceHub.Core.Tests;

/// <summary>
/// A deterministic pretend game: a car at constant (adjustable) speed on a track of known length,
/// reporting what a sim would (lap counter, timers, sectors). Lap time = Length / Speed exactly.
/// </summary>
public sealed class FakeGame
{
    public double Length = 1000;
    public double Speed = 50;              // m/s
    public double Dt = 1.0 / 60.0;
    public double T = 100;                 // arbitrary clock origin
    public double S;                       // metres into the lap
    public int Laps;
    public double LapTimer;
    public double LastLap;
    public bool InPitLane;
    public bool? LapValid = true;
    public double[] SectorBoundaries = { 0.3, 0.6 };
    public bool GameSectors = true;
    public bool ProvideCounter = true;
    public bool ProvideTimer = true;
    public bool ProvideWorld = true;
    public string Track = "test-track";
    public string Car = "test-car";
    /// <summary>Frames to wait before publishing LastLapTime after the line (simulates game lag).</summary>
    public int LastLapDelayFrames;
    public double LastLapOffset;

    private int _pendingLastLapFrames = -1;
    private double _pendingLastLap;

    public TelemetrySample Step()
    {
        T += Dt;
        S += Speed * Dt;
        LapTimer += Dt;
        if (S >= Length)
        {
            S -= Length;
            double lap = LapTimer - S / Speed;
            LapTimer = S / Speed;
            Laps++;
            if (LastLapDelayFrames > 0)
            {
                _pendingLastLap = lap + LastLapOffset;
                _pendingLastLapFrames = LastLapDelayFrames;
            }
            else LastLap = lap + LastLapOffset;
        }
        if (_pendingLastLapFrames > 0 && --_pendingLastLapFrames == 0) LastLap = _pendingLastLap;
        return Sample();
    }

    public TelemetrySample Sample()
    {
        double pct = S / Length;
        int sector = 1;
        foreach (var b in SectorBoundaries) if (pct >= b) sector++;
        return new TelemetrySample
        {
            Timestamp = T,
            GameName = "Fake",
            TrackId = Track,
            TrackName = Track,
            CarId = Car,
            CarName = Car,
            TrackLengthM = Length,
            KindHint = RunKindHint.Circuit,
            Throttle = 1,
            SpeedKmh = Speed * 3.6,
            Gear = 4,
            TrackPct = pct,
            HasWorldPosition = ProvideWorld,
            // A circular track, so world position is continuous across the start/finish line.
            WorldX = Length / (2 * Math.PI) * Math.Cos(2 * Math.PI * pct),
            WorldZ = Length / (2 * Math.PI) * Math.Sin(2 * Math.PI * pct),
            CompletedLaps = ProvideCounter ? Laps : -1,
            CurrentLapTime = ProvideTimer ? LapTimer : 0,
            LastLapTime = ProvideTimer ? LastLap : 0,
            CurrentSector = GameSectors ? sector : 0,
            SectorCount = GameSectors ? SectorBoundaries.Length + 1 : 0,
            LapValid = LapValid,
            InPitLane = InPitLane,
        };
    }

    public IEnumerable<TelemetrySample> Drive(double seconds)
    {
        int frames = (int)Math.Round(seconds / Dt);
        for (int i = 0; i < frames; i++) yield return Step();
    }

    /// <summary>Drive until the lap counter reaches <paramref name="laps"/> plus a few frames.</summary>
    public IEnumerable<TelemetrySample> DriveUntilLap(int laps, int extraFrames = 5)
    {
        while (Laps < laps) yield return Step();
        for (int i = 0; i < extraFrames; i++) yield return Step();
    }
}

/// <summary>A pretend rally game: countdown, running clock, finish, restart.</summary>
public sealed class FakeStage
{
    public double Length = 3000;
    public double Speed = 30;
    public double Dt = 1.0 / 60.0;
    public double T = 50;
    public double S;
    public double Timer;
    public double LastTime;
    public int Finishes;
    public bool Running;

    public TelemetrySample Sample() => new TelemetrySample
    {
        Timestamp = T,
        GameName = "FakeRally",
        TrackId = "stage-1",
        TrackName = "Stage 1",
        CarId = "rally-car",
        CarName = "Rally Car",
        TrackLengthM = Length,
        KindHint = RunKindHint.Stage,
        Throttle = Running ? 1 : 0,
        SpeedKmh = Running ? Speed * 3.6 : 0,
        Gear = 3,
        TrackPct = Math.Min(1, S / Length),
        HasWorldPosition = true,
        WorldX = S,
        WorldZ = 0,
        CompletedLaps = Finishes,
        CurrentLapTime = Timer,
        LastLapTime = LastTime,
    };

    /// <summary>Sit at the start with the clock at zero.</summary>
    public IEnumerable<TelemetrySample> Wait(double seconds)
    {
        int frames = (int)Math.Round(seconds / Dt);
        for (int i = 0; i < frames; i++) { T += Dt; yield return Sample(); }
    }

    /// <summary>Drive from the current position; finishes the stage if the end is reached.</summary>
    public IEnumerable<TelemetrySample> Drive(double seconds)
    {
        Running = true;
        int frames = (int)Math.Round(seconds / Dt);
        for (int i = 0; i < frames; i++)
        {
            T += Dt;
            if (S < Length)
            {
                S += Speed * Dt;
                Timer += Dt;
                if (S >= Length)
                {
                    double over = (S - Length) / Speed;
                    S = Length;
                    Timer -= over;
                    LastTime = Timer;
                    Finishes++;
                    Running = false;
                }
            }
            yield return Sample();
        }
    }

    /// <summary>Recovery: put the car back a little, stopped.</summary>
    public TelemetrySample Reset(double backMetres)
    {
        T += Dt;
        S = Math.Max(0, S - backMetres);
        Timer += Dt;
        var s = Sample();
        s.SpeedKmh = 0;
        return s;
    }

    public void Restart()
    {
        S = 0;
        Timer = 0;
        Running = false;
    }
}
