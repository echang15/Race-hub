using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Media;
using GameReaderCommon;
using RaceHub.Core;
using RaceHub.Core.Adapters;
using RaceHub.Core.Events;
using RaceHub.Core.Recording;
using RaceHub.Core.Simulation;
using RaceHub.Core.Telemetry;
using RaceHub.Core.Timing;
using SimHub.Plugins;

namespace RaceHubSimHub
{
    /// <summary>
    /// SimHub entry point. Kept thin: it turns SimHub's game data into Race Hub telemetry samples, saves
    /// settings, and exposes Race Hub values back to SimHub as properties, actions and events. All the
    /// real work happens in RaceHub.Core (compiled into this same DLL).
    /// </summary>
    [PluginDescription("TV broadcast dashboard, hot-seat timing and house lights for your rig. Open the dashboards in a browser on your TV or phone.")]
    [PluginAuthor("Race Hub")]
    [PluginName("Race Hub")]
    public class RaceHub : IPlugin, IDataPlugin, IWPFSettingsV2
    {
        private const string SettingsKey = "RaceHubSettings";

        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly ConcurrentQueue<RaceEvent> _pendingEvents = new ConcurrentQueue<RaceEvent>();
        private StatusDataReader _reader = new StatusDataReader();
        private TelemetryRecorder? _recorder;
        private DemoRunner? _demo;
        private PublicState _state = new PublicState();
        private volatile bool _settingsDirty;
        private double _lastSave;
        private double _lastProbe = double.NegativeInfinity;
        private double _gameStoppedAt = double.NaN;
        private string _recordingKey = "";

        public PluginManager PluginManager { get; set; } = null!;
        public ImageSource PictureIcon => null!;
        public string LeftMenuTitle => "Race Hub";

        internal RaceHubSettings Settings { get; private set; } = new RaceHubSettings();
        internal RaceHubHost Host { get; private set; } = null!;
        internal TelemetryRecorder? Recorder => _recorder;
        internal string PluginFolder { get; private set; } = "";
        internal string WebRoot { get; private set; } = "";
        internal string DataFolder { get; private set; } = "";

        public void Init(PluginManager pluginManager)
        {
            Log("Starting");
            Settings = this.ReadCommonSettings<RaceHubSettings>(SettingsKey, () => new RaceHubSettings()) ?? new RaceHubSettings();
            Settings.Normalize();

            PluginFolder = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? AppDomain.CurrentDomain.BaseDirectory;
            WebRoot = Path.Combine(PluginFolder, "RaceHub", "web");
            DataFolder = Path.Combine(PluginFolder, "PluginsData", "RaceHub");

            Host = new RaceHubHost(new RaceHubOptions
            {
                Port = Settings.Port,
                WebRoot = WebRoot,
                TelemetryHz = Settings.TelemetryHz,
                Source = "SimHub",
                Engine = BuildEngineOptions(),
            });
            Host.Log = Log;
            Host.LoadRoster(Settings.Drivers, Settings.ActiveDriverId);
            Host.RosterChanged += () => _settingsDirty = true;
            Host.RaceEventRaised += e =>
            {
                _pendingEvents.Enqueue(e);
                _recorder?.WriteEvent(e);
            };
            Host.Start();
            if (Host.ServerError != null) Log(Host.ServerError);

            _reader = new StatusDataReader { KindSetting = ParseKind(Settings.RunKind), SteeringPaths = Settings.SteeringPaths };
            _recorder = new TelemetryRecorder(Path.Combine(DataFolder, "recordings")) { Log = Log };

            RegisterProperties();
            RegisterActions();
            RegisterEvents();
            ApplyDemoMode();

            foreach (var url in Host.GetStatus().Urls) Log("Dashboards: " + url + "/tv  " + url + "/driver");
        }

        public void DataUpdate(PluginManager pluginManager, ref GameData data)
        {
            double now = _clock.Elapsed.TotalSeconds;
            try
            {
                bool running = data != null && data.GameRunning && data.NewData != null;
                if (_demo != null) _demo.Suspended = running;

                if (running)
                {
                    _gameStoppedAt = double.NaN;
                    var game = new GameState
                    {
                        Running = true,
                        Paused = data!.GameInMenu || data.GameReplay || ReadBool(data, "GamePaused"),
                        GameName = ReadGameName(data, pluginManager),
                    };
                    var sample = _reader.Read(game, data.NewData, now, path => pluginManager.GetPropertyValue(path));
                    Host.Push(sample);
                    _state = Host.GetPublicState();
                    UpdateRecording(sample, data.NewData!, pluginManager, now);
                }
                else
                {
                    if (double.IsNaN(_gameStoppedAt)) _gameStoppedAt = now;
                    // Close the recording a few seconds after the game stops, so each session gets its own file.
                    if (_recorder != null && _recorder.IsRecording && now - _gameStoppedAt > 5) _recorder.Stop();
                    if (_demo != null) _state = Host.GetPublicState();
                }

                while (_pendingEvents.TryDequeue(out var e)) TriggerSimHubEvent(e);

                if (_settingsDirty && now - _lastSave > 2) SaveSettings();
            }
            catch (Exception ex)
            {
                // Never let an exception escape into SimHub's data loop.
                if (now - _lastErrorLog > 10)
                {
                    _lastErrorLog = now;
                    Log("Data update error: " + ex);
                }
            }
        }

        private double _lastErrorLog = double.NegativeInfinity;

        public void End(PluginManager pluginManager)
        {
            Log("Stopping");
            _demo?.Stop();
            _recorder?.Stop();
            SaveSettings();
            Host?.Stop();
        }

        public System.Windows.Controls.Control GetWPFSettingsControl(PluginManager pluginManager) => new SettingsControl(this);

        // ------------------------------------------------------------------ settings

        internal void SaveSettings()
        {
            try
            {
                var drivers = Host.GetDrivers();
                Settings.Drivers = drivers.Drivers;
                Settings.ActiveDriverId = drivers.ActiveDriverId;
                this.SaveCommonSettings(SettingsKey, Settings);
                _settingsDirty = false;
                _lastSave = _clock.Elapsed.TotalSeconds;
            }
            catch (Exception ex)
            {
                Log("Could not save settings: " + ex.Message);
            }
        }

        internal void MarkSettingsDirty() => _settingsDirty = true;

        internal RunEngineOptions BuildEngineOptions() => new RunEngineOptions
        {
            CircuitSegments = Settings.CircuitSegments,
            StageSplits = Settings.StageSplits,
            CompareMode = Settings.ComparePreviousRun ? CompareMode.PreviousRun : CompareMode.PersonalBest,
            ForceKind = Settings.RunKind == "circuit" ? RunKind.Circuit : Settings.RunKind == "stage" ? RunKind.Stage : (RunKind?)null,
        };

        /// <summary>Applies timing settings changed in the settings tab (used for tracks seen from now on).</summary>
        internal void ApplyTimingSettings()
        {
            var o = BuildEngineOptions();
            Host.ConfigureEngine(e =>
            {
                e.CircuitSegments = o.CircuitSegments;
                e.StageSplits = o.StageSplits;
                e.CompareMode = o.CompareMode;
                e.ForceKind = o.ForceKind;
            });
            _reader.KindSetting = ParseKind(Settings.RunKind);
            MarkSettingsDirty();
        }

        internal void ApplyDemoMode()
        {
            _demo?.Stop();
            _demo = null;
            if (Settings.DemoMode)
            {
                _demo = new DemoRunner(Host, Settings.DemoKind == "stage" ? DemoMode.Stage : DemoMode.Circuit);
                _demo.Start();
                Log("Demo mode on");
            }
            MarkSettingsDirty();
        }

        internal void ApplyPort(int port)
        {
            Settings.Port = port;
            Settings.Normalize();
            Host.RestartServer(Settings.Port);
            MarkSettingsDirty();
        }

        private static RunKindSetting ParseKind(string kind) =>
            kind == "circuit" ? RunKindSetting.Circuit : kind == "stage" ? RunKindSetting.Stage : RunKindSetting.Auto;

        // ------------------------------------------------------------------ recording

        private void UpdateRecording(TelemetrySample sample, object newData, PluginManager pm, double now)
        {
            var rec = _recorder;
            if (rec == null) return;
            string key = sample.ComboKey;
            if (Settings.RecordTelemetry && !rec.IsRecording)
            {
                rec.Start($"{sample.GameName}-{sample.TrackName}");
                _recordingKey = key;
                _lastProbe = double.NegativeInfinity;
            }
            else if (rec.IsRecording && (!Settings.RecordTelemetry || key != _recordingKey))
            {
                rec.Stop();
                if (Settings.RecordTelemetry)
                {
                    rec.Start($"{sample.GameName}-{sample.TrackName}");
                    _recordingKey = key;
                    _lastProbe = double.NegativeInfinity;
                }
            }
            if (!rec.IsRecording) return;

            // Every 10 s, survey everything the game reports (so we can see what each sim provides).
            if (now - _lastProbe > 10)
            {
                _lastProbe = now;
                rec.WriteProbe(sample.Timestamp, StatusDataReader.Probe(newData, path => pm.GetPropertyValue(path), ProbePaths));
            }
            rec.Write(sample);
        }

        private static readonly string[] ProbePaths =
        {
            "DataCorePlugin.CurrentGame",
            "DataCorePlugin.GameRawData.mSteering",
            "DataCorePlugin.GameRawData.Physics.SteerAngle",
            "DataCorePlugin.GameRawData.Graphics.NormalizedCarPosition",
            "DataCorePlugin.GameRawData.Graphics.CurrentSectorIndex",
            "DataCorePlugin.GameRawData.Graphics.iCurrentTime",
            "DataCorePlugin.GameRawData.Graphics.Status",
            "DataCorePlugin.GameRawData.mGameState",
            "DataCorePlugin.GameRawData.mSessionState",
            "DataCorePlugin.GameData.StintTimeSpan",
        };

        // ------------------------------------------------------------------ SimHub properties, actions, events

        private void RegisterProperties()
        {
            this.AttachDelegate("ActiveDriver", () => _state.ActiveDriverName);
            this.AttachDelegate("ActiveDriverCode", () => _state.ActiveDriverCode);
            this.AttachDelegate("ActiveDriverColor", () => _state.ActiveDriverColor);
            this.AttachDelegate("Phase", () => _state.Phase);
            this.AttachDelegate("RunTime", () => _state.RunTime);
            this.AttachDelegate("RunNumber", () => _state.RunNumber);
            this.AttachDelegate("CurrentSegment", () => _state.CurrentSegment);
            this.AttachDelegate("LiveDeltaToPB", () => _state.DeltaToPersonalBest);
            this.AttachDelegate("LiveDeltaToLeader", () => _state.DeltaToLeader);
            this.AttachDelegate("RunValid", () => _state.RunValid);
            this.AttachDelegate("LastRunTime", () => _state.LastRunTime);
            this.AttachDelegate("LastRunResult", () => _state.LastRunResult);
            this.AttachDelegate("LastSegmentResult", () => _state.LastSegmentResult);
            this.AttachDelegate("PersonalBest", () => _state.PersonalBest);
            this.AttachDelegate("SessionBest", () => _state.SessionBest);
            this.AttachDelegate("SessionBestDriver", () => _state.SessionBestDriver);
            this.AttachDelegate("Recording", () => _recorder?.IsRecording ?? false);
            this.AttachDelegate("DashboardUrl", () => Host.GetStatus().Urls[0]);
        }

        private void RegisterActions()
        {
            this.AddAction("NextDriver", (a, b) => Host.CycleDriver(+1));
            this.AddAction("PreviousDriver", (a, b) => Host.CycleDriver(-1));
            this.AddAction("InvalidateRun", (a, b) => Host.InvalidateRun());
            this.AddAction("ResetSession", (a, b) => Host.ResetSession());
            this.AddAction("ToggleRecording", (a, b) =>
            {
                Settings.RecordTelemetry = !Settings.RecordTelemetry;
                MarkSettingsDirty();
            });
        }

        private static readonly string[] EventNames =
        {
            "SessionRecord", "PersonalBest", "RunCompleted", "RunInvalidated", "DriverChanged",
            "SegmentSessionBest", "SegmentPersonalBest", "SegmentSlower", "CarReset", "BigImpact",
        };

        private void RegisterEvents()
        {
            foreach (var name in EventNames) this.AddEvent(name);
        }

        private void TriggerSimHubEvent(RaceEvent e)
        {
            string? name = null;
            switch (e.Type)
            {
                case RaceEventType.SessionRecord: name = "SessionRecord"; break;
                case RaceEventType.PersonalBest: name = "PersonalBest"; break;
                case RaceEventType.RunCompleted: name = "RunCompleted"; break;
                case RaceEventType.RunInvalidated: name = "RunInvalidated"; break;
                case RaceEventType.DriverChanged: name = "DriverChanged"; break;
                case RaceEventType.CarReset: name = "CarReset"; break;
                case RaceEventType.BigImpact: name = "BigImpact"; break;
                case RaceEventType.SegmentCompleted:
                    name = e.Result == SegmentResult.SessionBest ? "SegmentSessionBest"
                         : e.Result == SegmentResult.PersonalBest ? "SegmentPersonalBest"
                         : e.Result == SegmentResult.Slower ? "SegmentSlower" : null;
                    break;
            }
            if (name != null) this.TriggerEvent(name);
        }

        // ------------------------------------------------------------------ helpers

        private static bool ReadBool(object obj, string property)
        {
            try
            {
                var p = obj.GetType().GetProperty(property);
                return p != null && p.GetValue(obj, null) is bool b && b;
            }
            catch { return false; }
        }

        private static string ReadGameName(object data, PluginManager pm)
        {
            try
            {
                var p = data.GetType().GetProperty("GameName");
                var v = p?.GetValue(data, null)?.ToString();
                if (!string.IsNullOrEmpty(v)) return v!;
            }
            catch { }
            try { return pm.GetPropertyValue("DataCorePlugin.CurrentGame")?.ToString() ?? ""; }
            catch { return ""; }
        }

        internal static void Log(string message)
        {
            try { SimHub.Logging.Current.Info("[RaceHub] " + message); }
            catch { /* logging must never break the plugin */ }
        }
    }
}
