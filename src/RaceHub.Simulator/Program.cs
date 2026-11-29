using System.Diagnostics;
using System.Globalization;
using RaceHub.Core;
using RaceHub.Core.Drivers;
using RaceHub.Core.Events;
using RaceHub.Core.Simulation;

// Race Hub simulator: drives a synthetic car through the real timing engine and web server, so the
// dashboards can be developed and demoed without SimHub or a game.
//
//   dotnet run --project src/RaceHub.Simulator -- --mode circuit
//   dotnet run --project src/RaceHub.Simulator -- --mode stage --speed 3
//
// Then open http://localhost:8899/tv

var opts = SimOptions.Parse(args);
if (opts.Help)
{
    Console.WriteLine("""
        Race Hub simulator
          --mode circuit|stage   circuit laps (default) or a point-to-point rally stage
          --port N               web server port (default 8899)
          --web DIR              built web app folder (default: auto-detect web/dist)
          --speed X              simulation speed multiplier (default 1)
          --drivers N            number of demo drivers, 1-4 (default 4)
          --stint N              timed laps/stages per driver before swapping (default 3)
          --seed N               random seed (default 1)
          --warmup S             fast-forward S simulated seconds first (fills the leaderboard)
          --replay FILE          play back a recording made by the SimHub plugin (.jsonl.gz)
          --quiet                don't print events
        """);
    return;
}

string webRoot = opts.WebRoot ?? FindWebRoot() ?? Path.Combine(Directory.GetCurrentDirectory(), "web", "dist");
var mode = opts.Mode == "stage" ? DemoMode.Stage : DemoMode.Circuit;
var demoDrivers = DemoDriver.Defaults().Take(Math.Clamp(opts.Drivers, 1, 4)).ToList();

var host = new RaceHubHost(new RaceHubOptions
{
    Port = opts.Port,
    WebRoot = webRoot,
    Source = "Simulator",
});
host.Log = m => Console.WriteLine($"[web] {m}");
host.Roster.Load(demoDrivers.Select(d => new Driver { Id = d.Id, Name = d.Name, Code = d.Code, Color = d.Color }), demoDrivers[0].Id);

if (opts.Replay != null)
{
    RunReplay(opts, webRoot);
    return;
}

var session = new DemoSession(mode, demoDrivers, opts.Seed) { RunsPerStint = opts.Stint };
session.DriverChangeRequested += d => host.SetActiveDriver(d.Id);

if (!opts.Quiet)
{
    host.RaceEventRaised += e =>
    {
        if (e.Type == RaceEventType.FlagChanged) return;
        var driver = e.DriverId != null ? host.Roster.Find(e.DriverId)?.Code ?? e.DriverId : "";
        var seg = e.Segment.HasValue ? (mode == DemoMode.Stage ? $" split {e.Segment + 1}" : $" S{e.Segment + 1}") : "";
        var time = e.Time.HasValue ? " " + FormatTime(e.Time.Value) : "";
        var result = e.Result != RaceHub.Core.Timing.SegmentResult.None ? $" [{e.Result}]" : "";
        var reason = e.Reason != null ? $" ({e.Reason})" : "";
        Console.WriteLine($"{DateTime.Now:HH:mm:ss} {e.Type,-16} {driver,-4}{seg}{time}{result}{reason}");
    };
}

host.Start();
Console.WriteLine($"Race Hub simulator ({mode}) — track '{session.Track.Name}', {session.Track.Length:0} m");
Console.WriteLine($"Serving {webRoot}");
foreach (var url in RaceHub.Core.Server.WebServer.LanUrls(opts.Port)) Console.WriteLine($"  TV:    {url}/tv");
Console.WriteLine($"  Local: http://localhost:{opts.Port}/tv");
Console.WriteLine("Press Ctrl+C to stop.");

var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

const double frame = 1.0 / 60.0;
if (opts.Warmup > 0)
{
    Console.WriteLine($"Fast-forwarding {opts.Warmup:0} s of simulated driving…");
    for (int i = 0; i < opts.Warmup / frame; i++) host.Push(session.Step(frame));
}
var clock = Stopwatch.StartNew();
double simDue = 0;
while (!cts.IsCancellationRequested)
{
    double now = clock.Elapsed.TotalSeconds;
    double target = now * opts.Speed;
    int steps = 0;
    while (simDue < target && steps < 600)
    {
        host.Push(session.Step(frame));
        simDue += frame;
        steps++;
    }
    if (steps >= 600) simDue = target; // can't keep up; skip ahead
    Thread.Sleep(5);
}

host.Stop();
Console.WriteLine("Stopped.");

static void RunReplay(SimOptions opts, string webRoot)
{
    if (!File.Exists(opts.Replay)) { Console.WriteLine($"Recording not found: {opts.Replay}"); return; }
    var host = new RaceHubHost(new RaceHubOptions { Port = opts.Port, WebRoot = webRoot, Source = "Replay" });
    host.Log = m => Console.WriteLine($"[web] {m}");
    if (!opts.Quiet)
        host.RaceEventRaised += e => Console.WriteLine($"{DateTime.Now:HH:mm:ss} {e}");
    host.Start();
    Console.WriteLine($"Replaying {opts.Replay} at {opts.Speed}x — open http://localhost:{opts.Port}/tv");

    var cts = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
    var clock = Stopwatch.StartNew();
    double? first = null;
    int count = 0;
    foreach (var sample in RaceHub.Core.Recording.TelemetryReplay.ReadSamples(opts.Replay!))
    {
        if (cts.IsCancellationRequested) break;
        first ??= sample.Timestamp;
        double due = (sample.Timestamp - first.Value) / opts.Speed;
        double wait = due - clock.Elapsed.TotalSeconds;
        if (wait > 0.002) Thread.Sleep(TimeSpan.FromSeconds(Math.Min(wait, 1.0)));
        host.Push(sample);
        count++;
    }
    Console.WriteLine($"Replay finished ({count} frames). Press Ctrl+C to exit.");
    while (!cts.IsCancellationRequested) Thread.Sleep(200);
    host.Stop();
}

static string FormatTime(double t)
{
    int m = (int)(t / 60);
    double s = t - m * 60;
    return m > 0 ? $"{m}:{s.ToString("00.000", CultureInfo.InvariantCulture)}" : s.ToString("0.000", CultureInfo.InvariantCulture);
}

static string? FindWebRoot()
{
    foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
    {
        var dir = new DirectoryInfo(start);
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, "web", "dist");
            if (File.Exists(Path.Combine(candidate, "index.html"))) return candidate;
            dir = dir.Parent;
        }
    }
    return null;
}

sealed class SimOptions
{
    public string Mode = "circuit";
    public int Port = 8899;
    public string? WebRoot;
    public double Speed = 1;
    public int Drivers = 4;
    public int Stint = 3;
    public int Seed = 1;
    public double Warmup;
    public string? Replay;
    public bool Quiet;
    public bool Help;

    public static SimOptions Parse(string[] args)
    {
        var o = new SimOptions();
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"Missing value for {a}");
            switch (a)
            {
                case "--mode": o.Mode = Next().ToLowerInvariant(); break;
                case "--port": o.Port = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                case "--web": o.WebRoot = Path.GetFullPath(Next()); break;
                case "--speed": o.Speed = double.Parse(Next(), CultureInfo.InvariantCulture); break;
                case "--drivers": o.Drivers = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                case "--stint": o.Stint = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                case "--seed": o.Seed = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                case "--replay": o.Replay = Path.GetFullPath(Next()); break;
                case "--warmup": o.Warmup = double.Parse(Next(), CultureInfo.InvariantCulture); break;
                case "--quiet": o.Quiet = true; break;
                case "-h": case "--help": o.Help = true; break;
                default: Console.WriteLine($"Ignoring unknown argument {a}"); break;
            }
        }
        return o;
    }
}
