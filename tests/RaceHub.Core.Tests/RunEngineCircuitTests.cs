using RaceHub.Core.Events;
using RaceHub.Core.Telemetry;
using RaceHub.Core.Timing;
using Xunit;

namespace RaceHub.Core.Tests;

public class RunEngineCircuitTests
{
    private string? _driver = "A";
    private readonly List<RaceEvent> _events = new();

    private RunEngine NewEngine(RunEngineOptions? options = null)
    {
        var e = new RunEngine(options, () => _driver);
        e.Event += ev => _events.Add(ev);
        return e;
    }

    private static void Feed(RunEngine engine, IEnumerable<TelemetrySample> samples)
    {
        foreach (var s in samples) engine.Process(s);
    }

    private static List<RunRecord> Completed(RunEngine e) => e.Combo!.Runs.Where(r => r.Completed).ToList();

    [Fact]
    public void OutLapIsIgnoredAndLapTimesMatchTheGame()
    {
        var game = new FakeGame { S = 500 }; // start mid-lap: first crossing ends the out-lap
        var engine = NewEngine();
        Feed(engine, game.DriveUntilLap(3));

        var runs = Completed(engine);
        Assert.Equal(2, runs.Count);
        Assert.All(runs, r => Assert.Equal(20.0, r.Time, 3));
        Assert.All(runs, r => Assert.True(r.Valid));
        Assert.Equal(RunPhase.Running, engine.Phase);
    }

    [Fact]
    public void GameSectorsSplitTheLapAndSumToLapTime()
    {
        var game = new FakeGame { S = 990 };
        var engine = NewEngine();
        Feed(engine, game.DriveUntilLap(2));

        var run = Completed(engine).Single();
        Assert.True(engine.Combo!.GameSectors);
        Assert.Equal(3, run.SegmentTimes.Length);
        Assert.Equal(6.0, run.SegmentTimes[0], 1);
        Assert.Equal(6.0, run.SegmentTimes[1], 1);
        Assert.Equal(8.0, run.SegmentTimes[2], 1);
        Assert.Equal(run.Time, run.SegmentTimes.Sum(), 3);
    }

    [Fact]
    public void DistanceSegmentsWhenGameHasNoSectors()
    {
        var game = new FakeGame { S = 990, GameSectors = false };
        var engine = NewEngine(new RunEngineOptions { CircuitSegments = 4 });
        Feed(engine, game.DriveUntilLap(2));

        var run = Completed(engine).Single();
        Assert.False(engine.Combo!.GameSectors);
        Assert.Equal(4, run.SegmentTimes.Length);
        Assert.All(run.SegmentTimes, t => Assert.Equal(5.0, t, 2));
    }

    [Fact]
    public void ClassifiesPurpleGreenYellowAcrossDrivers()
    {
        var game = new FakeGame { S = 990 };
        var engine = NewEngine();

        Feed(engine, game.DriveUntilLap(1));           // A's out-lap ends: timed lap starts
        Feed(engine, game.DriveUntilLap(2));           // A: 20.0 -> first ever: purple
        game.Speed = 40;
        Feed(engine, game.DriveUntilLap(3));           // A: 25.0 -> yellow
        game.Speed = 52;
        Feed(engine, game.DriveUntilLap(4));           // A: ~19.23 -> purple again

        var a = Completed(engine);
        Assert.Equal(SegmentResult.SessionBest, a[0].Result);
        Assert.Equal(SegmentResult.Slower, a[1].Result);
        Assert.Equal(SegmentResult.SessionBest, a[2].Result);
        Assert.All(a[1].SegmentResults, r => Assert.Equal(SegmentResult.Slower, r));

        // Driver B: first lap slower than A's best but it's B's first -> green (personal best)
        _driver = "B";
        engine.OnActiveDriverChanged("B", game.T);
        game.Speed = 45;
        Feed(engine, game.DriveUntilLap(5));           // out-lap for B (driver change voids the run)
        Feed(engine, game.DriveUntilLap(6));           // B: 22.2 -> green
        var b = Completed(engine).Where(r => r.DriverId == "B").ToList();
        Assert.Single(b);
        Assert.Equal(SegmentResult.PersonalBest, b[0].Result);
        Assert.Contains(_events, e => e.Type == RaceEventType.PersonalBest && e.DriverId == "B");
        // Records: A's first lap and A's third lap; B's lap was only a personal best.
        Assert.Equal(2, _events.Count(e => e.Type == RaceEventType.SessionRecord));
    }

    [Fact]
    public void SessionRecordEventsCarryPreviousHolder()
    {
        var game = new FakeGame { S = 990, Speed = 45 };
        var engine = NewEngine();
        Feed(engine, game.DriveUntilLap(2)); // A sets the first record
        _driver = "B";
        engine.OnActiveDriverChanged("B", game.T);
        game.Speed = 50;
        Feed(engine, game.DriveUntilLap(3)); // out-lap
        Feed(engine, game.DriveUntilLap(4)); // B beats A

        var records = _events.Where(e => e.Type == RaceEventType.SessionRecord).ToList();
        Assert.Equal(2, records.Count);
        Assert.Null(records[0].PreviousHolderId);
        Assert.Equal("A", records[1].PreviousHolderId);
        Assert.Equal("B", engine.Combo!.SessionBest!.DriverId);
    }

    [Fact]
    public void DriverChangeMidLapVoidsTheRun()
    {
        var game = new FakeGame { S = 990 };
        var engine = NewEngine();
        Feed(engine, game.DriveUntilLap(1));
        Feed(engine, game.Drive(10));
        _driver = "B";
        engine.OnActiveDriverChanged("B", game.T);

        Assert.Empty(Completed(engine));
        Assert.Contains(_events, e => e.Type == RaceEventType.RunAborted && e.Reason == "driver change");
        Assert.Equal(RunPhase.OutLap, engine.Phase);
        Feed(engine, game.DriveUntilLap(2)); // the rest of that lap is an out-lap
        Assert.Empty(Completed(engine));
    }

    [Fact]
    public void TeleportAbortsTheLap()
    {
        var game = new FakeGame { S = 990 };
        var engine = NewEngine();
        Feed(engine, game.DriveUntilLap(1));
        Feed(engine, game.Drive(5));
        game.S += 300; // jump forward
        Feed(engine, game.DriveUntilLap(2));

        Assert.Empty(Completed(engine));
        Assert.Contains(_events, e => e.Type == RaceEventType.RunAborted && e.Reason == "reset");
        Feed(engine, game.DriveUntilLap(3));
        Assert.Single(Completed(engine));
    }

    [Fact]
    public void TeleportDetectedFromProgressWhenNoWorldPosition()
    {
        var game = new FakeGame { S = 990, ProvideWorld = false };
        var engine = NewEngine();
        Feed(engine, game.DriveUntilLap(1));
        Feed(engine, game.Drive(5));
        game.S += 300;
        Feed(engine, game.DriveUntilLap(2));
        Assert.Contains(_events, e => e.Type == RaceEventType.RunAborted && e.Reason == "reset");
    }

    [Fact]
    public void PitLaneMakesTheLapInvalid()
    {
        var game = new FakeGame { S = 990 };
        var engine = NewEngine();
        Feed(engine, game.DriveUntilLap(1));
        game.InPitLane = true;
        Feed(engine, game.Drive(2));
        game.InPitLane = false;
        Feed(engine, game.DriveUntilLap(2));

        var run = Completed(engine).Single();
        Assert.False(run.Valid);
        Assert.Equal("pit lane", run.InvalidReason);
        Assert.Null(engine.Combo!.SessionBest);
    }

    [Fact]
    public void TrackLimitsInvalidateTheLap()
    {
        var game = new FakeGame { S = 990 };
        var engine = NewEngine();
        Feed(engine, game.DriveUntilLap(1));
        Feed(engine, game.Drive(8));
        game.LapValid = false;
        Feed(engine, game.Drive(1));
        Feed(engine, game.DriveUntilLap(2, extraFrames: 0));
        game.LapValid = true;
        Feed(engine, game.Drive(2));

        var run = Completed(engine).Single();
        Assert.False(run.Valid);
        Assert.Equal("track limits", run.InvalidReason);
        Assert.Equal(SegmentResult.Invalid, run.Result);
        Assert.Contains(_events, e => e.Type == RaceEventType.RunInvalidated);
        // The next lap started valid even though the flag was still false for a frame or two.
        Assert.True(engine.Current!.Valid);
    }

    [Fact]
    public void WorksWithProgressOnlyNoCounterNoTimer()
    {
        var game = new FakeGame { S = 990, ProvideCounter = false, ProvideTimer = false, GameSectors = false };
        var engine = NewEngine();
        Feed(engine, game.DriveUntilLap(3));

        var runs = Completed(engine);
        Assert.Equal(2, runs.Count);
        Assert.All(runs, r => Assert.Equal(20.0, r.Time, 1));
    }

    [Fact]
    public void AdoptsOfficialLapTimePublishedLate()
    {
        var game = new FakeGame { S = 990, LastLapDelayFrames = 4, LastLapOffset = 0.042 };
        var engine = NewEngine();
        Feed(engine, game.DriveUntilLap(2, extraFrames: 10));

        var run = Completed(engine).Single();
        Assert.Equal(20.042, run.Time, 3);
        Assert.Equal(20.042, engine.Combo!.Stats("A").Best!.Time, 3);
    }

    [Fact]
    public void LiveDeltaAgainstPersonalBest()
    {
        var game = new FakeGame { S = 990, Speed = 50 };
        var engine = NewEngine();
        Feed(engine, game.DriveUntilLap(2, extraFrames: 0)); // PB = 20 s
        game.Speed = 40;
        Feed(engine, game.Drive(12.5));                       // halfway at 40 m/s

        // At 500 m: 12.5 s vs 10 s reference.
        Assert.NotNull(engine.DeltaToPersonalBest);
        Assert.InRange(engine.DeltaToPersonalBest!.Value, 2.3, 2.6);
        Assert.InRange(engine.DeltaToLeader!.Value, 2.3, 2.6);
    }

    [Fact]
    public void ManualInvalidateRightAfterTheLineHitsThePreviousLap()
    {
        var game = new FakeGame { S = 990 };
        var engine = NewEngine();
        Feed(engine, game.DriveUntilLap(2));
        Assert.True(Completed(engine).Single().Valid);

        engine.InvalidateCurrentOrLast(game.T); // within grace period of the new lap
        Assert.False(Completed(engine).Single().Valid);
        Assert.Null(engine.Combo!.SessionBest);
        Assert.True(engine.Current!.Valid);
    }

    [Fact]
    public void LapRestartMidLapAborts()
    {
        var game = new FakeGame { S = 990 };
        var engine = NewEngine();
        Feed(engine, game.DriveUntilLap(1));
        Feed(engine, game.Drive(8));
        game.LapTimer = 0; // game restarted the lap without moving the car (hotlap restart)
        Feed(engine, game.Drive(1));
        Assert.Contains(_events, e => e.Type == RaceEventType.RunAborted && e.Reason == "restart");
    }

    [Fact]
    public void TrackChangeStartsNewCombo()
    {
        var game = new FakeGame { S = 990 };
        var engine = NewEngine();
        Feed(engine, game.DriveUntilLap(2));
        var first = engine.Combo!;
        game.Track = "other-track";
        Feed(engine, game.Drive(1));
        Assert.NotSame(first, engine.Combo);
        Assert.Contains(_events, e => e.Type == RaceEventType.TrackChanged);
        Assert.Equal(2, engine.Combos.Count());
    }

    [Fact]
    public void ResetSessionClearsRuns()
    {
        var game = new FakeGame { S = 990 };
        var engine = NewEngine();
        Feed(engine, game.DriveUntilLap(3));
        engine.ResetSession(game.T);
        Assert.Empty(engine.Combo!.Runs);
        Assert.Null(engine.Combo.SessionBest);
        Assert.Contains(_events, e => e.Type == RaceEventType.SessionReset);
    }

    [Fact]
    public void PausedFramesAreIgnored()
    {
        var game = new FakeGame { S = 990 };
        var engine = NewEngine();
        Feed(engine, game.DriveUntilLap(1));
        Feed(engine, game.Drive(5));
        for (int i = 0; i < 300; i++)
        {
            game.T += game.Dt; // clock moves, car and game timers don't
            var s = game.Sample();
            s.IsPaused = true;
            engine.Process(s);
        }
        Feed(engine, game.DriveUntilLap(2));
        Assert.Equal(20.0, Completed(engine).Single().Time, 3);
    }
}
