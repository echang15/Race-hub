using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using Newtonsoft.Json.Linq;
using RaceHub.Core.Drivers;
using RaceHub.Core.Events;
using RaceHub.Core.Simulation;
using RaceHub.Core.Timing;
using Xunit;

namespace RaceHub.Core.Tests;

public class SimulationTests
{
    [Theory]
    [InlineData(DemoMode.Circuit)]
    [InlineData(DemoMode.Stage)]
    public void EngineTimesMatchSimulatorGroundTruth(DemoMode mode)
    {
        var drivers = DemoDriver.Defaults();
        var session = new DemoSession(mode, drivers, seed: 3) { RunsPerStint = 2 };
        string active = drivers[0].Id;
        var engine = new RunEngine(null, () => active);
        session.DriverChangeRequested += d =>
        {
            active = d.Id;
            engine.OnActiveDriverChanged(d.Id, session.SimTime);
        };

        double simSeconds = mode == DemoMode.Circuit ? 1200 : 1500;
        for (int i = 0; i < simSeconds * 60; i++) engine.Process(session.Step(1.0 / 60));

        var completed = engine.Combos.SelectMany(c => c.Runs).Where(r => r.Completed).ToList();
        Assert.True(completed.Count >= 6, $"only {completed.Count} runs");
        Assert.Equal(session.TrueRunTimes.Count, completed.Count);
        for (int i = 0; i < completed.Count; i++)
            Assert.Equal(session.TrueRunTimes[i], completed[i].Time, 2);

        // Several drivers got a turn and the leaderboard has a session best.
        Assert.True(completed.Select(r => r.DriverId).Distinct().Count() >= 2);
        Assert.NotNull(engine.Combo!.SessionBest);
    }

    [Fact]
    public void TracksHaveSensibleLengthsAndSpeeds()
    {
        var circuit = SyntheticTrack.Circuit();
        Assert.InRange(circuit.Length, 3500, 3700);
        var v = circuit.SpeedProfile(CarParams.Gt(), Enumerable.Repeat(1.0, circuit.Count).ToArray(), false);
        double lap = circuit.ProfileTime(v);
        Assert.InRange(lap, 60, 110);

        var stage = SyntheticTrack.Stage();
        Assert.InRange(stage.Length, 5800, 6200);
        Assert.False(stage.Closed);
    }
}

public class RosterAndReferenceTests
{
    [Theory]
    [InlineData("Alex Marsh", "MAR")]
    [InlineData("jo", "JOX")]
    [InlineData("Sam", "SAM")]
    [InlineData("Max Verst-appen", "APP")]
    public void MakesBroadcastCodes(string name, string code) => Assert.Equal(code, DriverRoster.MakeCode(name));

    [Fact]
    public void RosterCyclesAndKeepsCodesUnique()
    {
        var r = new DriverRoster();
        var a = r.Add("Sam Smith");
        var b = r.Add("Sue Smith");
        Assert.NotEqual(a.Code, b.Code);
        Assert.NotEqual(a.Color, b.Color);
        r.SetActive(a.Id);
        Assert.Equal(b.Id, r.Neighbour(+1)!.Id);
        Assert.Equal(b.Id, r.Neighbour(-1)!.Id);
        Assert.Null(DriverRoster.NormalizeColor("zzz"));
        Assert.Equal("#ff0000", DriverRoster.NormalizeColor("FF0000"));
    }

    [Fact]
    public void ReferenceTraceInterpolates()
    {
        var trace = new List<TraceSample>
        {
            new() { Pct = 0.0, Time = 0 },
            new() { Pct = 0.5, Time = 10 },
        };
        var r = ReferenceTrace.FromTrace(trace, 30, 1.0)!;
        Assert.Equal(5, r.TimeAt(0.25), 6);
        Assert.Equal(20, r.TimeAt(0.75), 6);
        Assert.True(double.IsNaN(r.TimeAt(1.5)));
    }
}

public class ServerTests
{
    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private static async Task<JObject> ReceiveUntil(ClientWebSocket ws, Func<JObject, bool> match, int timeoutMs = 5000)
    {
        var buffer = new byte[1 << 16];
        using var cts = new CancellationTokenSource(timeoutMs);
        while (true)
        {
            var sb = new StringBuilder();
            WebSocketReceiveResult result;
            do
            {
                result = await ws.ReceiveAsync(buffer, cts.Token);
                sb.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
            } while (!result.EndOfMessage);
            var msg = JObject.Parse(sb.ToString());
            if (match(msg)) return msg;
        }
    }

    [Fact]
    public async Task StreamsSnapshotTelemetryAndAcceptsCommands()
    {
        int port = FreePort();
        var webRoot = Path.Combine(Path.GetTempPath(), "racehub-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(webRoot);
        File.WriteAllText(Path.Combine(webRoot, "index.html"), "<html>race hub test</html>");

        using var host = new RaceHubHost(new RaceHubOptions { Port = port, WebRoot = webRoot });
        var sam = host.Roster.Add("Sam Okafor");
        host.Start();
        try
        {
            using var http = new HttpClient();
            var health = await http.GetStringAsync($"http://localhost:{port}/api/health");
            Assert.Contains("\"ok\":true", health);
            var page = await http.GetStringAsync($"http://localhost:{port}/tv");
            Assert.Contains("race hub test", page); // SPA fallback
            var missing = await http.GetAsync($"http://localhost:{port}/nope.js");
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
            var traversal = await http.GetAsync($"http://localhost:{port}/..%2f..%2fetc%2fpasswd");
            Assert.DoesNotContain("root:", await traversal.Content.ReadAsStringAsync()); // never escapes the web root

            using var ws = new ClientWebSocket();
            await ws.ConnectAsync(new Uri($"ws://localhost:{port}/ws?hz=30"), CancellationToken.None);

            var snapshot = await ReceiveUntil(ws, m => (string?)m["type"] == "snapshot");
            Assert.Equal(sam.Id, (string?)snapshot["drivers"]!["activeDriverId"]);
            Assert.Equal("0.1.0", (string?)snapshot["server"]!["version"]);

            var game = new FakeGame { S = 990 };
            foreach (var s in game.DriveUntilLap(2)) host.Push(s);

            // Telemetry, the lap event and the updated leaderboard can arrive in any order.
            JObject? telemetry = null, ev = null, board = null;
            await ReceiveUntil(ws, m =>
            {
                var type = (string?)m["type"];
                if (type == "telemetry") telemetry ??= m;
                if (type == "event" && (string?)m["name"] == "runCompleted") ev ??= m;
                if (type == "leaderboard" && m["rows"]!.Any(r => r["best"] != null)) board ??= m;
                return telemetry != null && ev != null && board != null;
            });
            Assert.NotNull(telemetry!["thr"]);
            Assert.NotNull(telemetry["pct"]);
            Assert.Equal("sessionBest", (string?)ev!["result"]);
            Assert.Equal(20.0, (double)board!["rows"]![0]!["best"]!, 3);

            var cmd = Encoding.UTF8.GetBytes("{\"type\":\"command\",\"cmd\":\"addDriver\",\"name\":\"Jo Lindqvist\"}");
            await ws.SendAsync(cmd, WebSocketMessageType.Text, true, CancellationToken.None);
            var drivers = await ReceiveUntil(ws, m => (string?)m["type"] == "drivers" && m["drivers"]!.Count() == 2);
            Assert.Equal("LIN", (string?)drivers["drivers"]![1]!["code"]);

            await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);
        }
        finally
        {
            host.Stop();
            Directory.Delete(webRoot, true);
        }
    }

    [Fact]
    public async Task ServesHelpPageWhenWebAppNotBuilt()
    {
        int port = FreePort();
        using var host = new RaceHubHost(new RaceHubOptions { Port = port, WebRoot = Path.Combine(Path.GetTempPath(), "does-not-exist-" + Guid.NewGuid()) });
        host.Start();
        try
        {
            using var http = new HttpClient();
            var page = await http.GetStringAsync($"http://localhost:{port}/tv");
            Assert.Contains("npm run build", page);
        }
        finally { host.Stop(); }
    }
}
