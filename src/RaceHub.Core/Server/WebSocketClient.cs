using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace RaceHub.Core.Server
{
    /// <summary>
    /// One connected browser. Minimal RFC 6455 server-side implementation: text frames, ping/pong,
    /// close. Outgoing messages go through a single writer loop; telemetry is conflated (only the
    /// newest frame is kept) and rate-limited per client so a slow device never builds a backlog.
    /// </summary>
    public sealed class WebSocketClient : IDisposable
    {
        private const int MaxQueued = 1000;
        private const int MaxMessageBytes = 1 << 20;

        private readonly TcpClient _tcp;
        private readonly Stream _stream;
        private readonly ConcurrentQueue<byte[]> _queue = new ConcurrentQueue<byte[]>();
        private readonly SemaphoreSlim _signal = new SemaphoreSlim(0);
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private string? _latestTelemetry;
        private long _lastTelemetryTicks;
        private int _closed;

        internal WebSocketClient(TcpClient tcp, Stream stream, string path, string query, string remote, int telemetryHz)
        {
            _tcp = tcp;
            _stream = stream;
            Path = path;
            Query = query;
            RemoteEndPoint = remote;
            TelemetryHz = telemetryHz;
        }

        public string Id { get; } = Guid.NewGuid().ToString("N").Substring(0, 8);
        public string Path { get; }
        public string Query { get; }
        public string RemoteEndPoint { get; }
        public int TelemetryHz { get; set; }
        public DateTime ConnectedAtUtc { get; } = DateTime.UtcNow;
        public bool IsOpen => Volatile.Read(ref _closed) == 0;

        internal event Action<WebSocketClient, string>? MessageReceived;
        internal event Action<WebSocketClient>? Closed;

        /// <summary>Queues a message that must be delivered (timing, events, snapshots).</summary>
        public void Send(string json)
        {
            if (!IsOpen) return;
            if (_queue.Count > MaxQueued)
            {
                Close();
                return;
            }
            _queue.Enqueue(Frame(0x1, Encoding.UTF8.GetBytes(json)));
            Wake();
        }

        /// <summary>Replaces the pending telemetry frame (only the newest is ever sent).</summary>
        public void SetTelemetry(string json)
        {
            if (!IsOpen) return;
            Interlocked.Exchange(ref _latestTelemetry, json);
            Wake();
        }

        private void Wake()
        {
            // Keep the semaphore count at most ~1 so the writer never spins through stale wake-ups.
            if (_signal.CurrentCount == 0) _signal.Release();
        }

        internal Task RunAsync() => Task.WhenAll(Task.Run(ReadLoop), Task.Run(WriteLoop));

        private async Task WriteLoop()
        {
            var token = _cts.Token;
            long lastPing = DateTime.UtcNow.Ticks;
            try
            {
                while (!token.IsCancellationRequested && IsOpen)
                {
                    long minInterval = TelemetryHz > 0 ? TimeSpan.TicksPerSecond / TelemetryHz : 0;
                    long now = DateTime.UtcNow.Ticks;
                    long waitTicks = TimeSpan.TicksPerSecond * 5;
                    if (Volatile.Read(ref _latestTelemetry) != null)
                    {
                        long due = _lastTelemetryTicks + minInterval - now;
                        waitTicks = Math.Max(0, Math.Min(waitTicks, due));
                    }
                    if (waitTicks > 0)
                        await _signal.WaitAsync(TimeSpan.FromTicks(Math.Max(TimeSpan.TicksPerMillisecond, waitTicks)), token).ConfigureAwait(false);

                    while (_queue.TryDequeue(out var frame))
                        await _stream.WriteAsync(frame, 0, frame.Length, token).ConfigureAwait(false);

                    now = DateTime.UtcNow.Ticks;
                    if (now - _lastTelemetryTicks >= minInterval)
                    {
                        var t = Interlocked.Exchange(ref _latestTelemetry, null);
                        if (t != null)
                        {
                            var frame = Frame(0x1, Encoding.UTF8.GetBytes(t));
                            await _stream.WriteAsync(frame, 0, frame.Length, token).ConfigureAwait(false);
                            _lastTelemetryTicks = now;
                        }
                    }

                    if (now - lastPing > TimeSpan.TicksPerSecond * 15)
                    {
                        var ping = Frame(0x9, Array.Empty<byte>());
                        await _stream.WriteAsync(ping, 0, ping.Length, token).ConfigureAwait(false);
                        lastPing = now;
                    }
                }
            }
            catch (Exception)
            {
                // Connection dropped; fall through to close.
            }
            Close();
        }

        private async Task ReadLoop()
        {
            var header = new byte[14];
            var message = new MemoryStream();
            int messageOpcode = 0;
            try
            {
                while (IsOpen)
                {
                    await ReadExact(header, 0, 2).ConfigureAwait(false);
                    bool fin = (header[0] & 0x80) != 0;
                    int opcode = header[0] & 0x0F;
                    bool masked = (header[1] & 0x80) != 0;
                    long len = header[1] & 0x7F;
                    if (len == 126)
                    {
                        await ReadExact(header, 0, 2).ConfigureAwait(false);
                        len = (header[0] << 8) | header[1];
                    }
                    else if (len == 127)
                    {
                        await ReadExact(header, 0, 8).ConfigureAwait(false);
                        len = 0;
                        for (int i = 0; i < 8; i++) len = (len << 8) | header[i];
                    }
                    if (len < 0 || len > MaxMessageBytes) break;

                    var mask = new byte[4];
                    if (masked) await ReadExact(mask, 0, 4).ConfigureAwait(false);
                    var payload = new byte[len];
                    if (len > 0) await ReadExact(payload, 0, (int)len).ConfigureAwait(false);
                    if (masked)
                        for (int i = 0; i < payload.Length; i++) payload[i] ^= mask[i & 3];

                    switch (opcode)
                    {
                        case 0x0: // continuation
                        case 0x1: // text
                        case 0x2: // binary
                            if (opcode != 0) { messageOpcode = opcode; message.SetLength(0); }
                            message.Write(payload, 0, payload.Length);
                            if (message.Length > MaxMessageBytes) throw new IOException("message too large");
                            if (fin)
                            {
                                if (messageOpcode == 0x1)
                                    MessageReceived?.Invoke(this, Encoding.UTF8.GetString(message.ToArray()));
                                message.SetLength(0);
                            }
                            break;
                        case 0x8: // close
                            _queue.Enqueue(Frame(0x8, payload.Length >= 2 ? new[] { payload[0], payload[1] } : Array.Empty<byte>()));
                            Wake();
                            await Task.Delay(100).ConfigureAwait(false);
                            Close();
                            return;
                        case 0x9: // ping
                            _queue.Enqueue(Frame(0xA, payload));
                            Wake();
                            break;
                        case 0xA: // pong
                            break;
                        default:
                            throw new IOException("bad opcode");
                    }
                }
            }
            catch (Exception)
            {
                // Remote closed or sent garbage.
            }
            Close();
        }

        private async Task ReadExact(byte[] buffer, int offset, int count)
        {
            while (count > 0)
            {
                int n = await _stream.ReadAsync(buffer, offset, count, _cts.Token).ConfigureAwait(false);
                if (n <= 0) throw new EndOfStreamException();
                offset += n;
                count -= n;
            }
        }

        internal static byte[] Frame(int opcode, byte[] payload)
        {
            int len = payload.Length;
            int headerLen = len < 126 ? 2 : (len <= 0xFFFF ? 4 : 10);
            var frame = new byte[headerLen + len];
            frame[0] = (byte)(0x80 | opcode);
            if (len < 126)
            {
                frame[1] = (byte)len;
            }
            else if (len <= 0xFFFF)
            {
                frame[1] = 126;
                frame[2] = (byte)(len >> 8);
                frame[3] = (byte)len;
            }
            else
            {
                frame[1] = 127;
                long l = len;
                for (int i = 0; i < 8; i++) frame[2 + i] = (byte)(l >> (56 - 8 * i));
            }
            Buffer.BlockCopy(payload, 0, frame, headerLen, len);
            return frame;
        }

        public void Close()
        {
            if (Interlocked.Exchange(ref _closed, 1) != 0) return;
            try { _cts.Cancel(); } catch { }
            try { _stream.Dispose(); } catch { }
            try { _tcp.Close(); } catch { }
            try { _signal.Release(); } catch { }
            Closed?.Invoke(this);
        }

        public void Dispose() => Close();
    }
}
