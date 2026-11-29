using RaceHub.Core.Simulation;
using RaceHub.Core.Timing;
using Xunit;
using Xunit.Abstractions;

namespace RaceHub.Core.Tests;

public class StatsRegressionTests
{
    private readonly ITestOutputHelper _out;
    public StatsRegressionTests(ITestOutputHelper output) => _out = output;

    [Theory]
    [InlineData(DemoMode.Stage, 1)]
    [InlineData(DemoMode.Circuit, 1)]
    public void EveryDriverWithAValidRunHasABestAndRecordsAreConsistent(DemoMode mode, int stint)
    {
        var drivers = DemoDriver.Defaults();
        var session = new DemoSession(mode, drivers, seed: 1) { RunsPerStint = stint };
        string active = drivers[0].Id;
        var engine = new RunEngine(null, () => active);
        session.DriverChangeRequested += d => { active = d.Id; engine.OnActiveDriverChanged(d.Id, session.SimTime); };
        for (int i = 0; i < 1500 * 60; i++) engine.Process(session.Step(1.0 / 60));

        var combo = engine.Combo!;
        foreach (var r in combo.Runs) _out.WriteLine($"{r.Number} {r.DriverId} {r.Time:0.000} valid={r.Valid} completed={r.Completed} {r.Result}");
        foreach (var id in combo.Runs.Where(r => r.CountsForRecords).Select(r => r.DriverId).Distinct())
        {
            var st = combo.Stats(id);
            Assert.NotNull(st.Best);
            Assert.Equal(combo.Runs.Where(r => r.DriverId == id && r.CountsForRecords).Min(r => r.Time), st.Best!.Time, 6);
        }
        var fastest = combo.Runs.Where(r => r.CountsForRecords).OrderBy(r => r.Time).First();
        Assert.Same(fastest, combo.SessionBest);
        // Only runs that were the fastest so far may be labelled purple.
        double best = double.MaxValue;
        foreach (var r in combo.Runs.Where(r => r.CountsForRecords))
        {
            if (r.Result == SegmentResult.SessionBest) Assert.True(r.Time < best, $"run {r.Number} purple but not fastest");
            best = Math.Min(best, r.Time);
        }
    }
}
