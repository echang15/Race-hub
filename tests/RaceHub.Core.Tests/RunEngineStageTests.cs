using RaceHub.Core.Events;
using RaceHub.Core.Telemetry;
using RaceHub.Core.Timing;
using Xunit;

namespace RaceHub.Core.Tests;

public class RunEngineStageTests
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

    [Fact]
    public void StageRunsFromClockStartToFinishWithDistanceSplits()
    {
        var stage = new FakeStage { Length = 3000, Speed = 30 }; // 100 s
        var engine = NewEngine();
        Feed(engine, stage.Wait(2));
        Assert.Equal(RunKind.Stage, engine.Combo!.Kind);
        Assert.Equal(RunPhase.PreStart, engine.Phase);

        Feed(engine, stage.Drive(105));
        Assert.Equal(RunPhase.Finished, engine.Phase);

        var run = engine.Combo.Runs.Single();
        Assert.True(run.Completed);
        Assert.Equal(100.0, run.Time, 2);
        Assert.Equal(4, run.SegmentTimes.Length);
        Assert.All(run.SegmentTimes, t => Assert.Equal(25.0, t, 1));
        Assert.Equal(SegmentResult.SessionBest, run.Result);
    }

    [Fact]
    public void ResetsAreCountedNotAborted()
    {
        var stage = new FakeStage { Length = 3000, Speed = 30 };
        var engine = NewEngine();
        Feed(engine, stage.Wait(1));
        Feed(engine, stage.Drive(20));
        engine.Process(stage.Reset(15));
        Feed(engine, stage.Drive(100));

        var run = engine.Combo!.Runs.Single();
        Assert.True(run.Completed);
        Assert.Equal(1, run.Resets);
        Assert.True(run.Valid);
        Assert.Contains(_events, e => e.Type == RaceEventType.CarReset);
    }

    [Fact]
    public void RestartAbortsAndNextRunCounts()
    {
        var stage = new FakeStage { Length = 3000, Speed = 30 };
        var engine = NewEngine();
        Feed(engine, stage.Wait(1));
        Feed(engine, stage.Drive(40)); // passes the first split
        stage.Restart();
        Feed(engine, stage.Wait(2));
        Assert.Contains(_events, e => e.Type == RaceEventType.RunAborted && e.Reason == "restart");
        Assert.Equal(RunPhase.PreStart, engine.Phase);

        stage.Speed = 31;
        Feed(engine, stage.Drive(100));
        var completed = engine.Combo!.Runs.Where(r => r.Completed).ToList();
        Assert.Single(completed);
        Assert.Equal(3000 / 31.0, completed[0].Time, 2);
        // The aborted run's first split still counts towards bests.
        Assert.False(double.IsNaN(engine.Combo.SessionBestSegments[0]));
    }

    [Fact]
    public void SecondStageRunAfterFinishIsDetected()
    {
        var stage = new FakeStage { Length = 3000, Speed = 30 };
        var engine = NewEngine();
        Feed(engine, stage.Wait(1));
        Feed(engine, stage.Drive(105));
        Feed(engine, stage.Wait(3));     // sitting at the finish, clock frozen
        stage.Restart();
        Feed(engine, stage.Wait(2));     // back at the start, clock zero
        stage.Speed = 29;
        Feed(engine, stage.Drive(110));

        var completed = engine.Combo!.Runs.Where(r => r.Completed).ToList();
        Assert.Equal(2, completed.Count);
        Assert.Equal(SegmentResult.Slower, completed[1].Result);
    }

    [Fact]
    public void ProgressOnlyFinishIsExtrapolatedToTheLine()
    {
        // A game that reports a clock and progress, but no finish counter or official time.
        var stage = new FakeStage { Length = 3000, Speed = 30 };
        var engine = NewEngine();
        IEnumerable<TelemetrySample> Strip(IEnumerable<TelemetrySample> src) => src.Select(s => { s.CompletedLaps = -1; s.LastLapTime = 0; return s; });
        Feed(engine, Strip(stage.Wait(1)));
        Feed(engine, Strip(stage.Drive(104)));

        var run = engine.Combo!.Runs.Single();
        Assert.True(run.Completed);
        Assert.Equal(100.0, run.Time, 1);
    }

    [Fact]
    public void ForceKindOverridesHint()
    {
        var game = new FakeGame { S = 990 };
        var engine = NewEngine(new RunEngineOptions { ForceKind = RunKind.Stage });
        engine.Process(game.Step());
        Assert.Equal(RunKind.Stage, engine.Combo!.Kind);
    }
}
