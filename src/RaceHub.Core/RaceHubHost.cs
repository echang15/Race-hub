using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading;
using Newtonsoft.Json.Linq;
using RaceHub.Core.Drivers;
using RaceHub.Core.Events;
using RaceHub.Core.Protocol;
using RaceHub.Core.Server;
using RaceHub.Core.Telemetry;
using RaceHub.Core.Timing;

namespace RaceHub.Core
{
    public sealed class RaceHubOptions
    {
        public int Port { get; set; } = 8899;
        /// <summary>Folder containing the built web app (index.html + assets/).</summary>
        public string WebRoot { get; set; } = "web";
        /// <summary>Upper limit of telemetry frames per second per screen.</summary>
        public int TelemetryHz { get; set; } = 60;
        public bool StartServer { get; set; } = true;
        /// <summary>Shown to clients, e.g. "SimHub" or "Simulator".</summary>
        public string Source { get; set; } = "Race Hub";
        public RunEngineOptions Engine { get; set; } = new RunEngineOptions();
    }

    /// <summary>
    /// Composition root used by both the SimHub plugin and the simulator: feed it telemetry with
    /// <see cref="Push"/>; it runs the timing engine, keeps the roster, and streams state to browsers.
    /// Thread-safe: Push and commands may come from different threads.
    /// </summary>
    public sealed class RaceHubHost : IDisposable
    {
        public const string Version = "0.1.0";

        private readonly object _sync = new object();
        private readonly RaceHubOptions _options;
        private readonly ConcurrentQueue<RaceEvent> _events = new ConcurrentQueue<RaceEvent>();
        private readonly AutoResetEvent _wake = new AutoResetEvent(false);
        private readonly Stopwatch _clock = Stopwatch.StartNew();

        private TelemetrySample? _latest;
        private int _sampleSeq;
        private int _rosterVersion;
        private Thread? _loop;
        private volatile bool _running;

        public RaceHubHost(RaceHubOptions? options = null)
        {
            _options = options ?? new RaceHubOptions();
            Engine = new RunEngine(_options.Engine, () => Roster.ActiveDriverId);
            Engine.Event += e => _events.Enqueue(e);
        }

        public RaceHubOptions Options => _options;
        public DriverRoster Roster { get; } = new DriverRoster();
        public RunEngine Engine { get; }
        public WebServer? Server { get; private set; }
        /// <summary>Seconds since the host was created; used to timestamp commands.</summary>
        public double Now => _clock.Elapsed.TotalSeconds;

        /// <summary>Raised on the host's background thread for every race event (for WLED, SimHub events, logging).</summary>
        public event Action<RaceEvent>? RaceEventRaised;
        public Action<string>? Log { get; set; }

        public void Start()
        {
            lock (_sync)
            {
                if (Roster.All.Count == 0)
                {
                    var d = Roster.Add("Driver 1");
                    Roster.SetActive(d.Id);
                }
                else if (Roster.ActiveDriverId == null)
                {
                    Roster.SetActive(Roster.All[0].Id);
                }
            }

            if (_options.StartServer)
            {
                var server = new WebServer(_options.Port, _options.WebRoot)
                {
                    DefaultTelemetryHz = _options.TelemetryHz,
                    Log = m => Log?.Invoke(m),
                    ApiHandler = HandleApi,
                };
                server.ClientConnected += c => c.Send(SnapshotJson());
                server.MessageReceived += (c, m) => HandleClientMessage(m);
                server.Start();
                Server = server;
            }

            _running = true;
            _loop = new Thread(BroadcastLoop) { IsBackground = true, Name = "RaceHub broadcast" };
            _loop.Start();
        }

        public void Stop()
        {
            _running = false;
            _wake.Set();
            _loop?.Join(1000);
            _loop = null;
            Server?.Stop();
            Server = null;
        }

        public void Dispose() => Stop();

        /// <summary>Feed one telemetry frame (call at the game's data rate, typically 60 Hz).</summary>
        public void Push(TelemetrySample sample)
        {
            lock (_sync)
            {
                Engine.Process(sample);
                _latest = sample;
                _sampleSeq++;
            }
            _wake.Set();
        }

        // ------------------------------------------------------------------ commands (any thread)

        public bool SetActiveDriver(string? driverId)
        {
            lock (_sync)
            {
                if (!Roster.SetActive(driverId)) return false;
                Engine.OnActiveDriverChanged(driverId, Now);
                _rosterVersion++;
            }
            _wake.Set();
            return true;
        }

        public void CycleDriver(int direction)
        {
            string? id;
            lock (_sync) id = Roster.Neighbour(direction)?.Id;
            if (id != null) SetActiveDriver(id);
        }

        public Driver AddDriver(string name, string? code = null, string? color = null)
        {
            Driver d;
            lock (_sync)
            {
                d = Roster.Add(name, code, color);
                _rosterVersion++;
            }
            _wake.Set();
            return d;
        }

        public bool UpdateDriver(string id, string? name, string? code, string? color)
        {
            bool ok;
            lock (_sync)
            {
                ok = Roster.Update(id, name, code, color);
                if (ok) _rosterVersion++;
            }
            _wake.Set();
            return ok;
        }

        public bool RemoveDriver(string id)
        {
            bool ok;
            lock (_sync)
            {
                bool wasActive = Roster.ActiveDriverId == id;
                ok = Roster.Remove(id);
                if (ok)
                {
                    _rosterVersion++;
                    if (wasActive) Engine.OnActiveDriverChanged(null, Now);
                }
            }
            _wake.Set();
            return ok;
        }

        public void InvalidateRun()
        {
            lock (_sync) Engine.InvalidateCurrentOrLast(Now);
            _wake.Set();
        }

        public void ResetSession()
        {
            lock (_sync) Engine.ResetSession(Now);
            _wake.Set();
        }

        private void HandleClientMessage(string message)
        {
            JObject msg;
            try { msg = JObject.Parse(message); }
            catch { return; }
            if ((string?)msg["type"] != "command") return;

            string? cmd = (string?)msg["cmd"];
            switch (cmd)
            {
                case "setDriver": SetActiveDriver((string?)msg["driverId"]); break;
                case "nextDriver": CycleDriver(+1); break;
                case "prevDriver": CycleDriver(-1); break;
                case "addDriver": AddDriver((string?)msg["name"] ?? "", (string?)msg["code"], (string?)msg["color"]); break;
                case "updateDriver": UpdateDriver((string?)msg["id"] ?? "", (string?)msg["name"], (string?)msg["code"], (string?)msg["color"]); break;
                case "removeDriver": RemoveDriver((string?)msg["id"] ?? ""); break;
                case "invalidateRun": InvalidateRun(); break;
                case "resetSession": ResetSession(); break;
                default: Log?.Invoke("Unknown command: " + cmd); break;
            }
        }

        private string? HandleApi(string path)
        {
            switch (path)
            {
                case "/api/state": return SnapshotJson();
                case "/api/health": return "{\"ok\":true,\"version\":\"" + Version + "\"}";
                default: return null;
            }
        }

        // ------------------------------------------------------------------ broadcast loop

        public string SnapshotJson()
        {
            lock (_sync)
            {
                return Json.Serialize(new SnapshotDto
                {
                    Server = new ServerInfoDto { Version = Version, Urls = WebServer.LanUrls(_options.Port), Source = _options.Source },
                    Session = MessageBuilder.Session(Engine),
                    Drivers = MessageBuilder.Drivers(Roster),
                    Timing = MessageBuilder.Timing(Engine, Roster),
                    Leaderboard = MessageBuilder.Leaderboard(Engine, Roster),
                    History = MessageBuilder.History(Engine),
                });
            }
        }

        private void BroadcastLoop()
        {
            int sentSample = -1, sentVersion = -1, sentRoster = -1;
            string? sentComboKey = null;
            while (_running)
            {
                _wake.WaitOne(250);
                if (!_running) break;
                try
                {
                    string? telemetry = null, session = null, drivers = null, timing = null, leaderboard = null, history = null;
                    lock (_sync)
                    {
                        if (_sampleSeq != sentSample && _latest != null)
                        {
                            telemetry = Json.Serialize(MessageBuilder.Telemetry(_latest, Engine));
                            sentSample = _sampleSeq;
                        }
                        string? comboKey = Engine.Combo?.Key;
                        if (comboKey != sentComboKey)
                        {
                            session = Json.Serialize(MessageBuilder.Session(Engine));
                            sentComboKey = comboKey;
                        }
                        if (_rosterVersion != sentRoster)
                        {
                            drivers = Json.Serialize(MessageBuilder.Drivers(Roster));
                            sentRoster = _rosterVersion;
                            sentVersion = -1; // leaderboard rows follow the roster
                        }
                        if (Engine.Version != sentVersion)
                        {
                            timing = Json.Serialize(MessageBuilder.Timing(Engine, Roster));
                            leaderboard = Json.Serialize(MessageBuilder.Leaderboard(Engine, Roster));
                            history = Json.Serialize(MessageBuilder.History(Engine));
                            sentVersion = Engine.Version;
                        }
                    }

                    var server = Server;
                    if (server != null)
                    {
                        if (session != null) server.Broadcast(session);
                        if (drivers != null) server.Broadcast(drivers);
                        if (timing != null) server.Broadcast(timing);
                        if (leaderboard != null) server.Broadcast(leaderboard);
                        if (history != null) server.Broadcast(history);
                    }

                    while (_events.TryDequeue(out var e))
                    {
                        server?.Broadcast(Json.Serialize(MessageBuilder.Event(e)));
                        try { RaceEventRaised?.Invoke(e); }
                        catch (Exception ex) { Log?.Invoke("Event handler error: " + ex.Message); }
                    }

                    if (telemetry != null) server?.BroadcastTelemetry(telemetry);
                }
                catch (Exception ex)
                {
                    Log?.Invoke("Broadcast error: " + ex);
                }
            }
        }
    }
}
