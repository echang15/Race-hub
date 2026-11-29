using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using RaceHub.Core.Events;
using RaceHub.Core.Telemetry;

namespace RaceHub.Core.Recording
{
    /// <summary>
    /// Writes telemetry to gzip-compressed JSON lines: one "sample" line per frame, a "probe" line with
    /// every property the game reports (at the start and every few seconds), and "event" lines.
    /// Recordings are replayed by the simulator (--replay) and used as test fixtures. Writing happens
    /// on a background thread so the game's data loop never waits on the disk.
    /// </summary>
    public sealed class TelemetryRecorder : IDisposable
    {
        public static readonly JsonSerializerSettings Settings = new JsonSerializerSettings
        {
            ContractResolver = new CamelCasePropertyNamesContractResolver(),
            FloatFormatHandling = FloatFormatHandling.Symbol,
            Formatting = Formatting.None,
        };

        private readonly string _folder;
        private BlockingCollection<string>? _queue;
        private Thread? _writer;
        private long _samples;

        public TelemetryRecorder(string folder)
        {
            _folder = folder;
        }

        public bool IsRecording => _queue != null;
        public string? CurrentFile { get; private set; }
        public long Samples => Interlocked.Read(ref _samples);
        public DateTime StartedUtc { get; private set; }
        /// <summary>Recording stops by itself after this long, to protect disk space.</summary>
        public TimeSpan MaxDuration { get; set; } = TimeSpan.FromMinutes(60);
        public Action<string>? Log { get; set; }

        public string Folder => _folder;

        public void Start(string label)
        {
            if (IsRecording) return;
            Directory.CreateDirectory(_folder);
            var safe = new StringBuilder();
            foreach (var ch in label ?? "session")
                safe.Append(char.IsLetterOrDigit(ch) || ch == '-' ? ch : '_');
            var name = $"{DateTime.Now:yyyyMMdd-HHmmss}-{safe}.jsonl.gz";
            CurrentFile = Path.Combine(_folder, name);
            StartedUtc = DateTime.UtcNow;
            Interlocked.Exchange(ref _samples, 0);

            var queue = new BlockingCollection<string>(boundedCapacity: 20000);
            var file = CurrentFile;
            _writer = new Thread(() => WriteLoop(queue, file)) { IsBackground = true, Name = "RaceHub recorder" };
            _queue = queue;
            _writer.Start();
            Enqueue(JsonConvert.SerializeObject(new { type = "header", version = RaceHubHost.Version, startedUtc = StartedUtc, label }, Settings));
            Log?.Invoke("Recording telemetry to " + CurrentFile);
        }

        public void Stop()
        {
            var q = _queue;
            if (q == null) return;
            _queue = null;
            q.CompleteAdding();
            _writer?.Join(3000);
            _writer = null;
            Log?.Invoke($"Recording stopped ({Samples} samples): {CurrentFile}");
        }

        public void Write(TelemetrySample s)
        {
            if (_queue == null) return;
            if (DateTime.UtcNow - StartedUtc > MaxDuration)
            {
                Stop();
                return;
            }
            var obj = JObject.FromObject(s, JsonSerializer.Create(Settings));
            obj.AddFirst(new JProperty("type", "sample"));
            Enqueue(obj.ToString(Formatting.None));
            Interlocked.Increment(ref _samples);
        }

        public void WriteProbe(double timestamp, IDictionary<string, object?> properties)
        {
            if (_queue == null) return;
            Enqueue(JsonConvert.SerializeObject(new { type = "probe", timestamp, properties }, Settings));
        }

        public void WriteEvent(RaceEvent e)
        {
            if (_queue == null) return;
            var obj = JObject.FromObject(e, JsonSerializer.Create(Settings));
            obj.AddFirst(new JProperty("type", "event"));
            Enqueue(obj.ToString(Formatting.None));
        }

        private void Enqueue(string line)
        {
            var q = _queue;
            if (q == null) return;
            try { q.TryAdd(line); }
            catch (InvalidOperationException) { /* stopped meanwhile */ }
        }

        private void WriteLoop(BlockingCollection<string> queue, string path)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
                using (var gz = new GZipStream(fs, CompressionLevel.Fastest))
                using (var w = new StreamWriter(gz, new UTF8Encoding(false)))
                {
                    foreach (var line in queue.GetConsumingEnumerable())
                        w.WriteLine(line);
                }
            }
            catch (Exception ex)
            {
                Log?.Invoke("Recording failed: " + ex.Message);
            }
        }

        public void Dispose() => Stop();
    }

    /// <summary>Reads recordings written by <see cref="TelemetryRecorder"/>.</summary>
    public static class TelemetryReplay
    {
        public static IEnumerable<TelemetrySample> ReadSamples(string path)
        {
            var serializer = JsonSerializer.Create(TelemetryRecorder.Settings);
            foreach (var line in ReadLines(path))
            {
                if (line.Length == 0) continue;
                JObject obj;
                try { obj = JObject.Parse(line); }
                catch (JsonException) { continue; }
                if ((string?)obj["type"] != "sample") continue;
                var sample = obj.ToObject<TelemetrySample>(serializer);
                if (sample != null) yield return sample;
            }
        }

        public static IEnumerable<JObject> ReadProbes(string path)
        {
            foreach (var line in ReadLines(path))
            {
                if (!line.Contains("\"probe\"")) continue;
                JObject obj;
                try { obj = JObject.Parse(line); }
                catch (JsonException) { continue; }
                if ((string?)obj["type"] == "probe") yield return obj;
            }
        }

        private static IEnumerable<string> ReadLines(string path)
        {
            using (var fs = File.OpenRead(path))
            using (Stream input = path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) ? new GZipStream(fs, CompressionMode.Decompress) : (Stream)fs)
            using (var reader = new StreamReader(input, Encoding.UTF8))
            {
                string? line;
                while (true)
                {
                    try { line = reader.ReadLine(); }
                    catch (InvalidDataException) { yield break; } // truncated file (e.g. SimHub closed mid-write)
                    catch (EndOfStreamException) { yield break; }
                    if (line == null) yield break;
                    yield return line;
                }
            }
        }
    }
}
