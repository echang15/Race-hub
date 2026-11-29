using RaceHub.Core.Adapters;
using RaceHub.Core.Recording;
using RaceHub.Core.Simulation;
using RaceHub.Core.Telemetry;
using Xunit;

namespace RaceHub.Core.Tests;

/// <summary>Look-alike of SimHub's StatusDataBase: same property names and value conventions.</summary>
public class FakeStatusData
{
    public double Throttle { get; set; } = 75;          // 0..100
    public double Brake { get; set; }
    public double Clutch { get; set; } = 100;
    public double SpeedKmh { get; set; } = 182.5;
    public string Gear { get; set; } = "4";
    public double Rpms { get; set; } = 7200;
    public double MaxRpm { get; set; } = 8500;
    public double TrackPositionPercent { get; set; } = 0.25;
    public double[] CarCoordinates { get; set; } = { 120.5, 3.2, -455.1 };
    public int CompletedLaps { get; set; } = 3;
    public TimeSpan CurrentLapTime { get; set; } = TimeSpan.FromSeconds(31.25);
    public TimeSpan LastLapTime { get; set; } = TimeSpan.FromSeconds(92.5);
    public int CurrentSectorIndex { get; set; } = 2;
    public int SectorsCount { get; set; } = 3;
    public int IsInPitLane { get; set; }
    public int PitLimiterOn { get; set; }
    public bool LapInvalidated { get; set; }
    public string TrackId { get; set; } = "spa";
    public string TrackName { get; set; } = "Spa-Francorchamps";
    public string TrackConfig { get; set; } = "GP";
    public string CarId { get; set; } = "gt3_x";
    public string CarModel { get; set; } = "GT3 X";
    public double TrackLength { get; set; } = 7004;
    public double AccelerationSway { get; set; } = 9.80665 * 1.5;
    public double AccelerationSurge { get; set; } = -9.80665 * 0.8;
    public int Flag_Yellow { get; set; } = 1;
}

public class StatusDataReaderTests
{
    private static readonly GameState Ams2 = new() { Running = true, Paused = false, GameName = "Automobilista2" };

    [Fact]
    public void MapsSimHubPropertiesAndUnits()
    {
        var reader = new StatusDataReader();
        var s = reader.Read(Ams2, new FakeStatusData(), 12.5, path => path == "DataCorePlugin.GameRawData.mSteering" ? (object)(-0.25f) : null);

        Assert.Equal(0.75, s.Throttle, 6);
        Assert.Equal(0, s.Brake, 6);
        Assert.Equal(1, s.Clutch, 6);
        Assert.Equal(-0.25, s.Steering, 6);
        Assert.Equal(182.5, s.SpeedKmh, 6);
        Assert.Equal(4, s.Gear);
        Assert.Equal(7200, s.Rpm);
        Assert.Equal(0.25, s.TrackPct, 6);
        Assert.True(s.HasWorldPosition);
        Assert.Equal(120.5, s.WorldX, 6);
        Assert.Equal(-455.1, s.WorldZ, 6);
        Assert.Equal(3, s.CompletedLaps);
        Assert.Equal(31.25, s.CurrentLapTime, 6);
        Assert.Equal(92.5, s.LastLapTime, 6);
        Assert.Equal(2, s.CurrentSector);
        Assert.Equal(3, s.SectorCount);
        Assert.True(s.LapValid);
        Assert.False(s.InPitLane);
        Assert.Equal("spa|GP", s.TrackId);
        Assert.Equal("Spa-Francorchamps GP", s.TrackName);
        Assert.Equal("gt3_x", s.CarId);
        Assert.Equal("GT3 X", s.CarName);
        Assert.Equal(7004, s.TrackLengthM);
        Assert.Equal(1.5, s.GLat, 6);
        Assert.Equal(-0.8, s.GLong, 6);
        Assert.Equal(RunKindHint.Circuit, s.KindHint);
        Assert.True(s.Flags.HasFlag(RaceFlags.Yellow));
        Assert.Equal(12.5, s.Timestamp);
    }

    [Fact]
    public void HandlesMissingPropertiesAndOddValues()
    {
        var reader = new StatusDataReader();
        var s = reader.Read(Ams2, new { Gear = "R", Throttle = 150, LapInvalidated = true, IsInPit = true }, 1);
        Assert.Equal(-1, s.Gear);
        Assert.Equal(1, s.Throttle);
        Assert.False(s.LapValid);
        Assert.True(s.InPitLane);
        Assert.True(double.IsNaN(s.TrackPct));
        Assert.False(s.HasWorldPosition);
        Assert.Equal(-1, s.CompletedLaps);
        Assert.Equal(0, s.Steering);

        var none = reader.Read(new GameState { Running = false, GameName = "" }, null, 2);
        Assert.False(none.GameRunning);
    }

    [Fact]
    public void ProgressGivenAsPercentIsNormalized()
    {
        var reader = new StatusDataReader();
        var data = new FakeStatusData { TrackPositionPercent = 55 };
        Assert.Equal(0.55, reader.Read(Ams2, data, 1).TrackPct, 6);
        data.TrackPositionPercent = 0.5; // stays in percent mode for this game
        Assert.Equal(0.005, reader.Read(Ams2, data, 2).TrackPct, 6);
    }

    [Theory]
    [InlineData("AssettoCorsaRally", RunKindSetting.Auto, RunKindHint.Stage)]
    [InlineData("EAWRC23", RunKindSetting.Auto, RunKindHint.Stage)]
    [InlineData("Automobilista2", RunKindSetting.Auto, RunKindHint.Circuit)]
    [InlineData("Automobilista2", RunKindSetting.Stage, RunKindHint.Stage)]
    [InlineData("DirtRally2", RunKindSetting.Circuit, RunKindHint.Circuit)]
    public void DetectsRunKind(string game, RunKindSetting setting, RunKindHint expected)
    {
        var reader = new StatusDataReader { KindSetting = setting };
        Assert.Equal(expected, reader.DetectKind(game));
    }

    [Fact]
    public void ProbeListsSimpleProperties()
    {
        var probe = StatusDataReader.Probe(new FakeStatusData(), p => 42.0, new[] { "X.Y" });
        Assert.Equal(75.0, probe["Throttle"]);
        Assert.Equal(31.25, probe["CurrentLapTime"]);
        Assert.Equal("4", probe["Gear"]);
        Assert.Equal(3, ((System.Collections.IList)probe["CarCoordinates"]!).Count);
        Assert.Equal(42.0, probe["@X.Y"]);
    }
}

public class RecordingTests
{
    [Fact]
    public void RecordsAndReplaysSamplesWithProbes()
    {
        var folder = Path.Combine(Path.GetTempPath(), "racehub-rec-" + Guid.NewGuid().ToString("N"));
        try
        {
            var session = new DemoSession(DemoMode.Circuit, seed: 2);
            var written = new List<TelemetrySample>();
            using (var rec = new TelemetryRecorder(folder))
            {
                rec.Start("Automobilista2 Spa/GP");
                rec.WriteProbe(0, StatusDataReader.Probe(new FakeStatusData()));
                for (int i = 0; i < 600; i++)
                {
                    var s = session.Step(1.0 / 60);
                    written.Add(s);
                    rec.Write(s);
                }
                rec.Stop();
                Assert.Equal(600, rec.Samples);
                Assert.True(File.Exists(rec.CurrentFile));
                Assert.DoesNotContain("/", Path.GetFileName(rec.CurrentFile));
            }

            var file = Directory.GetFiles(folder).Single();
            var read = TelemetryReplay.ReadSamples(file).ToList();
            Assert.Equal(600, read.Count);
            Assert.Equal(written[599].Timestamp, read[599].Timestamp, 9);
            Assert.Equal(written[300].TrackPct, read[300].TrackPct, 9);
            Assert.Equal(written[300].Gear, read[300].Gear);
            Assert.Equal(written[300].TrackName, read[300].TrackName);
            Assert.Single(TelemetryReplay.ReadProbes(file));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void NaNProgressSurvivesRoundTrip()
    {
        var folder = Path.Combine(Path.GetTempPath(), "racehub-rec-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var rec = new TelemetryRecorder(folder);
            rec.Start("nan");
            rec.Write(new TelemetrySample { Timestamp = 1 });
            rec.Stop();
            var s = TelemetryReplay.ReadSamples(rec.CurrentFile!).Single();
            Assert.True(double.IsNaN(s.TrackPct));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }
}

public class DemoRunnerTests
{
    [Fact]
    public void DemoRunnerFeedsTheHostUsingTheRoster()
    {
        using var host = new RaceHubHost(new RaceHubOptions { StartServer = false });
        host.AddDriver("Ann Able");
        host.AddDriver("Bob Baker");
        host.Start();
        using var demo = new DemoRunner(host, DemoMode.Circuit);
        demo.Start();
        Thread.Sleep(600);
        demo.Stop();
        var status = host.GetStatus();
        Assert.Equal("Simulator", status.Game);
        Assert.NotNull(status.LastSampleAgeS);
    }
}
