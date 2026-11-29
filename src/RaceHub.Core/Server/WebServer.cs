using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace RaceHub.Core.Server
{
    /// <summary>
    /// Small dependency-free HTTP + WebSocket server on a raw TcpListener. Serves the built web app
    /// (single-page: unknown paths fall back to index.html), a JSON API hook, and WebSockets on /ws.
    /// Binding with TcpListener needs no admin rights or URL reservations on Windows.
    /// </summary>
    public sealed class WebServer : IDisposable
    {
        private const string WsGuid = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";

        private readonly int _port;
        private readonly string _webRoot;
        private readonly ConcurrentDictionary<string, WebSocketClient> _clients = new ConcurrentDictionary<string, WebSocketClient>();
        private TcpListener? _listener;
        private CancellationTokenSource? _cts;

        public WebServer(int port, string webRoot)
        {
            _port = port;
            _webRoot = Path.GetFullPath(webRoot);
        }

        public int Port => _port;
        public string WebRoot => _webRoot;
        public bool IsRunning => _listener != null;
        /// <summary>Default telemetry rate per client; a client can ask for less with ?hz=N on the WebSocket URL.</summary>
        public int DefaultTelemetryHz { get; set; } = 60;
        public IReadOnlyCollection<WebSocketClient> Clients => _clients.Values.ToList();

        public event Action<WebSocketClient>? ClientConnected;
        public event Action<WebSocketClient, string>? MessageReceived;
        public event Action<WebSocketClient>? ClientDisconnected;
        /// <summary>Handles GET /api/... ; return JSON text, or null for 404.</summary>
        public Func<string, string?>? ApiHandler { get; set; }
        public Action<string>? Log { get; set; }

        public void Start()
        {
            if (_listener != null) return;
            _cts = new CancellationTokenSource();
            _listener = new TcpListener(IPAddress.Any, _port);
            _listener.Start();
            Log?.Invoke($"Web server listening on port {_port}, serving {_webRoot}");
            Task.Run(() => AcceptLoop(_listener, _cts.Token));
        }

        public void Stop()
        {
            var l = _listener;
            _listener = null;
            try { _cts?.Cancel(); } catch { }
            try { l?.Stop(); } catch { }
            foreach (var c in _clients.Values) c.Close();
            _clients.Clear();
        }

        public void Dispose() => Stop();

        public void Broadcast(string json)
        {
            foreach (var c in _clients.Values) c.Send(json);
        }

        public void BroadcastTelemetry(string json)
        {
            foreach (var c in _clients.Values) c.SetTelemetry(json);
        }

        private async Task AcceptLoop(TcpListener listener, CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                TcpClient tcp;
                try
                {
                    tcp = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
                }
                catch (ObjectDisposedException) { return; }
                catch (SocketException) { if (token.IsCancellationRequested) return; continue; }
                catch (InvalidOperationException) { return; }

                _ = Task.Run(() => HandleConnection(tcp));
            }
        }

        private async Task HandleConnection(TcpClient tcp)
        {
            string remote = tcp.Client.RemoteEndPoint?.ToString() ?? "?";
            NetworkStream? stream = null;
            try
            {
                tcp.NoDelay = true;
                stream = tcp.GetStream();
                var request = await ReadRequest(stream).ConfigureAwait(false);
                if (request == null) { tcp.Close(); return; }

                if (request.IsWebSocket && request.Path == "/ws")
                {
                    await AcceptWebSocket(tcp, stream, request, remote).ConfigureAwait(false);
                    return; // socket ownership moved to the client
                }

                await HandleHttp(stream, request).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log?.Invoke($"HTTP error from {remote}: {ex.Message}");
            }
            try { stream?.Dispose(); } catch { }
            try { tcp.Close(); } catch { }
        }

        private async Task AcceptWebSocket(TcpClient tcp, NetworkStream stream, HttpRequest request, string remote)
        {
            string key = request.Header("sec-websocket-key") ?? "";
            string accept;
            using (var sha1 = SHA1.Create())
                accept = Convert.ToBase64String(sha1.ComputeHash(Encoding.ASCII.GetBytes(key.Trim() + WsGuid)));

            var response = "HTTP/1.1 101 Switching Protocols\r\n" +
                           "Upgrade: websocket\r\n" +
                           "Connection: Upgrade\r\n" +
                           "Sec-WebSocket-Accept: " + accept + "\r\n\r\n";
            var bytes = Encoding.ASCII.GetBytes(response);
            await stream.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);

            int hz = DefaultTelemetryHz;
            var hzParam = request.QueryParam("hz");
            if (hzParam != null && int.TryParse(hzParam, out var requested) && requested > 0)
                hz = Math.Min(requested, DefaultTelemetryHz);

            var client = new WebSocketClient(tcp, stream, request.Path, request.Query, remote, hz);
            client.MessageReceived += (c, m) => MessageReceived?.Invoke(c, m);
            client.Closed += c =>
            {
                if (_clients.TryRemove(c.Id, out _))
                {
                    Log?.Invoke($"Client disconnected: {c.RemoteEndPoint}");
                    ClientDisconnected?.Invoke(c);
                }
            };
            _clients[client.Id] = client;
            Log?.Invoke($"Client connected: {remote} ({hz} Hz)");
            var run = client.RunAsync();
            ClientConnected?.Invoke(client);
            await run.ConfigureAwait(false);
        }

        private async Task HandleHttp(Stream stream, HttpRequest request)
        {
            if (request.Method != "GET" && request.Method != "HEAD")
            {
                await WriteResponse(stream, 405, "Method Not Allowed", "text/plain", Encoding.UTF8.GetBytes("Method not allowed"), request, "no-store").ConfigureAwait(false);
                return;
            }

            if (request.Path.StartsWith("/api/", StringComparison.Ordinal))
            {
                string? json = null;
                try { json = ApiHandler?.Invoke(request.Path); } catch (Exception ex) { Log?.Invoke("API error: " + ex.Message); }
                if (json == null)
                    await WriteResponse(stream, 404, "Not Found", "application/json", Encoding.UTF8.GetBytes("{\"error\":\"not found\"}"), request, "no-store").ConfigureAwait(false);
                else
                    await WriteResponse(stream, 200, "OK", "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json), request, "no-store").ConfigureAwait(false);
                return;
            }

            var file = ResolveFile(request.Path);
            if (file == null)
            {
                if (!File.Exists(Path.Combine(_webRoot, "index.html")))
                {
                    var page = Encoding.UTF8.GetBytes(MissingWebPage);
                    await WriteResponse(stream, 200, "OK", "text/html; charset=utf-8", page, request, "no-store").ConfigureAwait(false);
                    return;
                }
                await WriteResponse(stream, 404, "Not Found", "text/plain", Encoding.UTF8.GetBytes("Not found"), request, "no-store").ConfigureAwait(false);
                return;
            }

            var body = File.ReadAllBytes(file);
            bool hashedAsset = request.Path.StartsWith("/assets/", StringComparison.Ordinal);
            string cache = hashedAsset ? "public, max-age=31536000, immutable" : "no-cache";
            await WriteResponse(stream, 200, "OK", MimeTypes.For(file), body, request, cache).ConfigureAwait(false);
        }

        /// <summary>Maps a URL path to a file under the web root; extension-less paths fall back to index.html.</summary>
        internal string? ResolveFile(string urlPath)
        {
            string rel;
            try { rel = Uri.UnescapeDataString(urlPath); } catch { return null; }
            rel = rel.Replace('\\', '/').TrimStart('/');
            if (rel.Length == 0 || rel.EndsWith("/", StringComparison.Ordinal)) rel += "index.html";

            string full;
            try { full = Path.GetFullPath(Path.Combine(_webRoot, rel)); } catch { return null; }
            string root = _webRoot.EndsWith(Path.DirectorySeparatorChar.ToString()) ? _webRoot : _webRoot + Path.DirectorySeparatorChar;
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return null;

            if (File.Exists(full)) return full;
            if (string.IsNullOrEmpty(Path.GetExtension(rel)))
            {
                var index = Path.Combine(_webRoot, "index.html");
                if (File.Exists(index)) return index;
            }
            return null;
        }

        private static async Task WriteResponse(Stream stream, int status, string reason, string contentType, byte[] body, HttpRequest request, string cacheControl)
        {
            var sb = new StringBuilder();
            sb.Append("HTTP/1.1 ").Append(status).Append(' ').Append(reason).Append("\r\n");
            sb.Append("Content-Type: ").Append(contentType).Append("\r\n");
            sb.Append("Content-Length: ").Append(body.Length).Append("\r\n");
            sb.Append("Cache-Control: ").Append(cacheControl).Append("\r\n");
            sb.Append("X-Content-Type-Options: nosniff\r\n");
            sb.Append("Connection: close\r\n\r\n");
            var head = Encoding.ASCII.GetBytes(sb.ToString());
            await stream.WriteAsync(head, 0, head.Length).ConfigureAwait(false);
            if (request.Method != "HEAD" && body.Length > 0)
                await stream.WriteAsync(body, 0, body.Length).ConfigureAwait(false);
            await stream.FlushAsync().ConfigureAwait(false);
        }

        private static async Task<HttpRequest?> ReadRequest(Stream stream)
        {
            var buffer = new byte[16 * 1024];
            int total = 0;
            int headerEnd = -1;
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
            {
                while (headerEnd < 0)
                {
                    if (total >= buffer.Length) return null;
                    var readTask = stream.ReadAsync(buffer, total, buffer.Length - total);
                    var done = await Task.WhenAny(readTask, Task.Delay(Timeout.Infinite, timeout.Token)).ConfigureAwait(false);
                    if (done != readTask) return null;
                    int n = await readTask.ConfigureAwait(false);
                    if (n <= 0) return null;
                    total += n;
                    headerEnd = IndexOfHeaderEnd(buffer, total);
                }
            }
            return HttpRequest.Parse(Encoding.ASCII.GetString(buffer, 0, headerEnd));
        }

        private static int IndexOfHeaderEnd(byte[] b, int len)
        {
            for (int i = 3; i < len; i++)
                if (b[i - 3] == '\r' && b[i - 2] == '\n' && b[i - 1] == '\r' && b[i] == '\n') return i - 3;
            return -1;
        }

        private static readonly object UrlCacheLock = new object();
        private static List<string> _cachedAddresses = new List<string>();
        private static DateTime _cachedAt = DateTime.MinValue;

        /// <summary>LAN URLs where phones/TV can reach this server, for display and QR codes.</summary>
        public static List<string> LanUrls(int port, string path = "")
        {
            List<string> hosts;
            lock (UrlCacheLock)
            {
                // Listing network adapters is slow; addresses rarely change. Refresh every 10 s.
                if (DateTime.UtcNow - _cachedAt > TimeSpan.FromSeconds(10))
                {
                    _cachedAddresses = LanAddresses();
                    _cachedAt = DateTime.UtcNow;
                }
                hosts = _cachedAddresses;
            }
            var urls = hosts.Select(h => $"http://{h}:{port}{path}").ToList();
            if (urls.Count == 0) urls.Add($"http://localhost:{port}{path}");
            return urls;
        }

        private static List<string> LanAddresses()
        {
            var urls = new List<string>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    var props = ni.GetIPProperties();
                    bool hasGateway = props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
                    foreach (var ua in props.UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        if (IPAddress.IsLoopback(ua.Address)) continue;
                        var host = ua.Address.ToString();
                        if (hasGateway) urls.Insert(0, host); else urls.Add(host);
                    }
                }
            }
            catch
            {
                // Network enumeration can fail in restricted environments; fall back below.
            }
            return urls.Distinct().ToList();
        }

        private const string MissingWebPage =
            "<!doctype html><html><head><meta charset=utf-8><title>Race Hub</title>" +
            "<style>body{font-family:system-ui;background:#0b0d12;color:#e6e6e6;padding:40px}code{background:#222;padding:2px 6px;border-radius:4px}</style>" +
            "</head><body><h1>Race Hub is running</h1><p>The web app hasn't been built yet. In the repository run " +
            "<code>cd web</code>, <code>npm install</code>, <code>npm run build</code>, then reload.</p></body></html>";

        internal sealed class HttpRequest
        {
            public string Method = "";
            public string Path = "/";
            public string Query = "";
            public readonly Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            public string? Header(string name) => Headers.TryGetValue(name, out var v) ? v : null;

            public bool IsWebSocket =>
                (Header("upgrade") ?? "").IndexOf("websocket", StringComparison.OrdinalIgnoreCase) >= 0 &&
                Header("sec-websocket-key") != null;

            public string? QueryParam(string name)
            {
                foreach (var part in Query.Split('&'))
                {
                    var kv = part.Split(new[] { '=' }, 2);
                    if (kv.Length == 2 && kv[0] == name) return Uri.UnescapeDataString(kv[1]);
                }
                return null;
            }

            public static HttpRequest? Parse(string head)
            {
                var lines = head.Split(new[] { "\r\n" }, StringSplitOptions.None);
                if (lines.Length == 0) return null;
                var first = lines[0].Split(' ');
                if (first.Length < 2) return null;
                var req = new HttpRequest { Method = first[0].ToUpperInvariant() };
                var target = first[1];
                int q = target.IndexOf('?');
                req.Path = q >= 0 ? target.Substring(0, q) : target;
                req.Query = q >= 0 ? target.Substring(q + 1) : "";
                for (int i = 1; i < lines.Length; i++)
                {
                    int c = lines[i].IndexOf(':');
                    if (c <= 0) continue;
                    req.Headers[lines[i].Substring(0, c).Trim()] = lines[i].Substring(c + 1).Trim();
                }
                return req;
            }
        }
    }

    internal static class MimeTypes
    {
        public static string For(string path)
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".html": return "text/html; charset=utf-8";
                case ".js": case ".mjs": return "text/javascript; charset=utf-8";
                case ".css": return "text/css; charset=utf-8";
                case ".json": case ".webmanifest": return "application/json; charset=utf-8";
                case ".svg": return "image/svg+xml";
                case ".png": return "image/png";
                case ".jpg": case ".jpeg": return "image/jpeg";
                case ".webp": return "image/webp";
                case ".ico": return "image/x-icon";
                case ".woff": return "font/woff";
                case ".woff2": return "font/woff2";
                case ".ttf": return "font/ttf";
                case ".mp3": return "audio/mpeg";
                case ".wav": return "audio/wav";
                case ".txt": return "text/plain; charset=utf-8";
                default: return "application/octet-stream";
            }
        }
    }
}
