using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace CsvJsonGui
{
    internal sealed class PathRequest
    {
        public string Path { get; set; }
    }

    internal sealed class HeadersRequest
    {
        public string Encoding { get; set; }
    }

    internal sealed class ConvertRequest
    {
        public FormatDefinition Format { get; set; }
        public string Encoding { get; set; }
        public string Separator { get; set; }
    }

    internal sealed class FormatRequest
    {
        public FormatDefinition Format { get; set; }
    }

    internal sealed class ExportFormatRequest
    {
        public string Path { get; set; }
        public FormatDefinition Format { get; set; }
    }

    internal sealed class ExportJsonRequest
    {
        public string Path { get; set; }
        public FormatDefinition Format { get; set; }
        public string Encoding { get; set; }
        public string Separator { get; set; }
    }

    /// <summary>
    /// 只监听本机回环地址的小型 HTTP 服务：把内嵌的界面资源发给浏览器，并把界面请求转给 <see cref="AppSession"/>。
    /// 每次启动生成一个随机令牌，所有 /api 请求都要带上它，避免其他网页或本机进程随意调用。
    /// 传输层使用 TcpListener（而不是 HttpListener）：HttpListener 在 Windows 上需要预先注册 URL ACL，
    /// 普通用户（非管理员）会启动失败；TcpListener 绑定 127.0.0.1 即可，无需任何系统配置。
    /// </summary>
    internal sealed class LocalServer
    {
        private const int MaxJsonBody = 8 * 1024 * 1024;
        private const long MaxUploadBytes = 256L * 1024 * 1024;
        private const int WatchdogMilliseconds = 90000;
        private const int MaxHeaderLineBytes = 8192;
        private const int MaxHeaderCount = 100;

        private static readonly HashSet<string> GetRoutes = new HashSet<string>(StringComparer.Ordinal)
        {
            "/api/state",
            "/api/fs/list"
        };

        private static readonly HashSet<string> PostRoutes = new HashSet<string>(StringComparer.Ordinal)
        {
            "/api/csv/open",
            "/api/csv/upload",
            "/api/csv/close",
            "/api/csv/headers",
            "/api/convert",
            "/api/format/save",
            "/api/format/import",
            "/api/format/export",
            "/api/export",
            "/api/output/open",
            "/api/notice/dismiss",
            "/api/quit"
        };

        private static readonly JsonSerializerOptions Json = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        private readonly AppSession _session;
        private readonly ManualResetEventSlim _stopped = new ManualResetEventSlim(false);
        private readonly object _liveness = new object();
        private readonly string _token;
        private readonly int _preferredPort;
        private readonly bool _expectClient;

        private TcpListener _listener;
        private int _port;
        private int _liveConnections;
        private bool _everConnected;
        private Timer _idleTimer;
        private Timer _watchdog;
        private volatile bool _stopping;

        public LocalServer(AppSession session, int preferredPort, bool expectClient)
        {
            _session = session;
            _preferredPort = preferredPort;
            _expectClient = expectClient;
            _token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        }

        public string Token
        {
            get { return _token; }
        }

        /// <summary>长连接断开后等多久判定界面已经关掉（刷新页面会立刻重连，所以可以短）。</summary>
        internal int IdleGraceMilliseconds { get; set; } = 8000;

        /// <summary>
        /// 界面全部断开后是否自动退出。浏览器模式用 true；窗口模式改成 false，退出以窗口关闭为准。
        /// </summary>
        public bool ExitWhenClientsDisconnect { get; set; } = true;

        /// <summary>长连接的保活间隔；写入失败即说明浏览器已经关掉了标签页。</summary>
        internal int LivePingMilliseconds { get; set; } = 2000;

        public string Url
        {
            get { return "http://127.0.0.1:" + _port.ToString() + "/"; }
        }

        public void Start()
        {
            _listener = BindListener();

            Thread thread = new Thread(AcceptLoop);
            thread.IsBackground = true;
            thread.Name = "CsvJson.LocalServer";
            thread.Start();

            if (_expectClient)
            {
                // 浏览器始终没连上（例如默认浏览器打不开）时不留下后台进程。
                _watchdog = new Timer(
                    delegate
                    {
                        bool connected;
                        lock (_liveness)
                        {
                            connected = _everConnected;
                        }

                        if (!connected)
                            Shutdown();
                    },
                    null,
                    WatchdogMilliseconds,
                    Timeout.Infinite);
            }
        }

        private TcpListener BindListener()
        {
            int start = _preferredPort > 0 ? _preferredPort : 0;
            int attempts = _preferredPort > 0 ? 20 : 1;

            for (int i = 0; i < attempts; i++)
            {
                int port = start == 0 ? 0 : start + i;
                if (port > 65535)
                    break;

                TcpListener listener = new TcpListener(IPAddress.Loopback, port);

                try
                {
                    listener.Start(64);
                    _port = ((IPEndPoint)listener.LocalEndpoint).Port;
                    return listener;
                }
                catch (SocketException)
                {
                    // 端口被占用，尝试下一个。
                }
            }

            TcpListener fallback = new TcpListener(IPAddress.Loopback, 0);
            fallback.Start(64);
            _port = ((IPEndPoint)fallback.LocalEndpoint).Port;
            return fallback;
        }

        public void WaitForShutdown()
        {
            _stopped.Wait();
        }

        public void Shutdown()
        {
            if (_stopping)
                return;

            _stopping = true;

            try
            {
                TcpListener listener = _listener;
                if (listener != null)
                    listener.Stop();
            }
            catch
            {
                // 监听器已经关闭。
            }

            lock (_liveness)
            {
                if (_idleTimer != null)
                {
                    _idleTimer.Dispose();
                    _idleTimer = null;
                }

                if (_watchdog != null)
                {
                    _watchdog.Dispose();
                    _watchdog = null;
                }
            }

            _stopped.Set();
        }

        private void AcceptLoop()
        {
            TcpListener listener = _listener;

            while (!_stopping)
            {
                TcpClient client;

                try
                {
                    client = listener.AcceptTcpClient();
                }
                catch (Exception)
                {
                    break;
                }

                _ = Task.Run(delegate { HandleConnection(client); });
            }
        }

        private void HandleConnection(TcpClient client)
        {
            using (client)
            {
                try
                {
                    client.NoDelay = true;
                    client.ReceiveTimeout = 15000;
                    client.SendTimeout = 30000;

                    NetworkStream stream = client.GetStream();
                    ClientReader reader = new ClientReader(stream);
                    RequestInfo request = ReadRequest(reader);

                    if (request == null)
                    {
                        WriteBadRequest(stream);
                        return;
                    }

                    Responder response = new Responder(stream);
                    string expect = request.Header("Expect");

                    if (expect != null &&
                        expect.IndexOf("100-continue", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        byte[] interim = Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n");
                        stream.Write(interim, 0, interim.Length);
                        stream.Flush();
                    }

                    // 上传文件可能有 256 MB，给请求体的读取留足时间。
                    client.ReceiveTimeout = 300000;
                    Handle(request, response);
                }
                catch (IOException)
                {
                    // 客户端断开，或请求格式不完整。
                }
                catch (SocketException)
                {
                    // 连接被重置。
                }
                catch (ObjectDisposedException)
                {
                    // 服务在请求处理过程中关闭。
                }
                catch (Exception)
                {
                    // 单个连接的问题不能影响其他连接。
                }
            }
        }

        private static RequestInfo ReadRequest(ClientReader reader)
        {
            string requestLine = reader.ReadLine(MaxHeaderLineBytes);

            if (string.IsNullOrEmpty(requestLine))
                return null;

            string[] parts = requestLine.Split(' ');

            if (parts.Length != 3 ||
                !parts[2].StartsWith("HTTP/1.", StringComparison.Ordinal) ||
                parts[1].Length == 0 ||
                parts[1][0] != '/')
            {
                return null;
            }

            string method = parts[0].ToUpperInvariant();
            string target = parts[1];
            int question = target.IndexOf('?');
            string rawPath = question < 0 ? target : target.Substring(0, question);
            string query = question < 0 ? "" : target.Substring(question);

            string path;
            try
            {
                path = Uri.UnescapeDataString(rawPath);
            }
            catch (UriFormatException)
            {
                return null;
            }

            Dictionary<string, string> headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; ; i++)
            {
                if (i >= MaxHeaderCount)
                    return null;

                string line = reader.ReadLine(MaxHeaderLineBytes);

                if (line == null)
                    return null;

                if (line.Length == 0)
                    break;

                int colon = line.IndexOf(':');

                if (colon <= 0)
                    return null;

                string name = line.Substring(0, colon).Trim();
                string value = line.Substring(colon + 1).Trim();

                if (name.Length == 0)
                    return null;

                string existing;
                if (headers.TryGetValue(name, out existing))
                    headers[name] = existing + ", " + value;
                else
                    headers[name] = value;
            }

            bool chunked = false;
            string transferEncoding;

            if (headers.TryGetValue("Transfer-Encoding", out transferEncoding))
                chunked = transferEncoding.IndexOf("chunked", StringComparison.OrdinalIgnoreCase) >= 0;

            long contentLength = 0;

            if (!chunked)
            {
                string declared;

                if (headers.TryGetValue("Content-Length", out declared))
                {
                    if (!long.TryParse(declared, NumberStyles.None, CultureInfo.InvariantCulture, out contentLength) ||
                        contentLength < 0)
                    {
                        return null;
                    }
                }
            }

            RequestBodyStream body = new RequestBodyStream(reader, chunked, contentLength);

            return new RequestInfo
            {
                Method = method,
                Path = path,
                Query = query,
                Headers = headers,
                InputStream = body
            };
        }

        private void Handle(RequestInfo request, Responder response)
        {
            try
            {
                if (!HostAllowed(request.Header("Host")))
                {
                    response.WriteText(403, "forbidden host");
                    return;
                }

                string path = request.Path;

                if (string.Equals(path, "/api/live", StringComparison.Ordinal))
                {
                    HandleLive(request, response);
                    return;
                }

                if (path.StartsWith("/api/", StringComparison.Ordinal))
                {
                    HandleApi(request, response, path);
                    return;
                }

                HandleStatic(request, response, path);
            }
            catch (Exception ex)
            {
                response.TryWriteJson(500, new { ok = false, error = "内部错误：" + ex.Message });
            }
        }

        private void HandleApi(RequestInfo request, Responder response, string path)
        {
            if (!TokenOk(request))
            {
                response.WriteJson(401, new { ok = false, error = "缺少访问令牌，请重新从程序打开界面。" });
                return;
            }

            string method = request.Method;
            bool isGet = string.Equals(method, "GET", StringComparison.Ordinal);
            bool isPost = string.Equals(method, "POST", StringComparison.Ordinal);
            bool wantsGet = GetRoutes.Contains(path);

            if (!wantsGet && !PostRoutes.Contains(path))
            {
                response.WriteJson(404, new { ok = false, error = "未知的接口：" + path });
                return;
            }

            if (wantsGet ? !isGet : !isPost)
            {
                response.WriteJson(405, new { ok = false, error = "不支持的请求方法。" });
                return;
            }

            try
            {
                switch (path)
                {
                    case "/api/state":
                        response.WriteJson(200, _session.Snapshot());
                        return;

                    case "/api/notice/dismiss":
                        _session.DismissNotice();
                        response.WriteJson(200, _session.Snapshot());
                        return;

                    case "/api/fs/list":
                    {
                        string target = QueryValue(request.Query, "path");
                        bool showAll = string.Equals(
                            QueryValue(request.Query, "all"),
                            "1",
                            StringComparison.Ordinal);
                        string extensions = QueryValue(request.Query, "ext");

                        response.WriteJson(200, _session.List(target, showAll, extensions));
                        return;
                    }

                    case "/api/csv/open":
                    {
                        PathRequest payload = ReadJson<PathRequest>(request);
                        _session.OpenCsv(payload.Path);
                        response.WriteJson(200, _session.Snapshot());
                        return;
                    }

                    case "/api/csv/upload":
                    {
                        string name = QueryValue(request.Query, "name");
                        _session.UseUploadedCsv(name, request.InputStream, MaxUploadBytes);
                        response.WriteJson(200, _session.Snapshot());
                        return;
                    }

                    case "/api/csv/close":
                        _session.CloseCsv();
                        response.WriteJson(200, _session.Snapshot());
                        return;

                    case "/api/csv/headers":
                    {
                        HeadersRequest payload = ReadJson<HeadersRequest>(request);
                        List<string> headers = _session.ReadHeaders(payload.Encoding);
                        response.WriteJson(200, new { ok = true, headers = headers });
                        return;
                    }

                    case "/api/convert":
                    {
                        ConvertRequest payload = ReadJson<ConvertRequest>(request);
                        ConversionResult result = _session.Convert(
                            payload.Format,
                            payload.Encoding,
                            payload.Separator);

                        response.WriteJson(200, Describe(result));
                        return;
                    }

                    case "/api/format/save":
                    {
                        FormatRequest payload = ReadJson<FormatRequest>(request);
                        string warning = _session.SaveFormat(payload.Format);
                        response.WriteJson(200, new
                        {
                            ok = true,
                            warning = warning,
                            state = _session.Snapshot()
                        });
                        return;
                    }

                    case "/api/format/import":
                    {
                        PathRequest payload = ReadJson<PathRequest>(request);
                        FormatDefinition imported = _session.ImportFormat(payload.Path);
                        response.WriteJson(200, new { ok = true, format = imported });
                        return;
                    }

                    case "/api/format/export":
                    {
                        ExportFormatRequest payload = ReadJson<ExportFormatRequest>(request);
                        _session.ExportFormat(payload.Path, payload.Format);
                        response.WriteJson(200, new { ok = true, path = payload.Path });
                        return;
                    }

                    case "/api/export":
                    {
                        ExportJsonRequest payload = ReadJson<ExportJsonRequest>(request);
                        ConversionResult result = _session.ExportJson(
                            payload.Path,
                            payload.Format,
                            payload.Encoding,
                            payload.Separator);

                        response.WriteJson(200, new
                        {
                            ok = true,
                            path = _session.LastOutputPath,
                            rowCount = result.RowCount,
                            columnCount = result.ColumnCount
                        });
                        return;
                    }

                    case "/api/output/open":
                        _session.OpenOutputLocation();
                        response.WriteJson(200, new { ok = true });
                        return;

                    case "/api/quit":
                        response.WriteJson(200, new { ok = true });
                        Task.Run(delegate
                        {
                            Thread.Sleep(150);
                            Shutdown();
                        });
                        return;

                    default:
                        response.WriteJson(404, new { ok = false, error = "未知的接口：" + path });
                        return;
                }
            }
            catch (JsonException)
            {
                response.WriteJson(400, new { ok = false, error = "请求格式不正确。" });
            }
            catch (Exception ex) when (IsExpected(ex))
            {
                response.WriteJson(200, new { ok = false, error = ex.Message });
            }
            catch (Exception ex)
            {
                response.WriteJson(500, new { ok = false, error = "内部错误：" + ex.Message });
            }
        }

        private void HandleStatic(RequestInfo request, Responder response, string path)
        {
            if (string.Equals(path, "/", StringComparison.Ordinal) ||
                string.Equals(path, "/index.html", StringComparison.Ordinal))
            {
                if (!TokenOk(request))
                {
                    response.WriteBytes(
                        403,
                        "text/html; charset=utf-8",
                        Encoding.UTF8.GetBytes(LaunchPage));
                    return;
                }

                WriteResource(response, "ui.index.html", "text/html; charset=utf-8");
                return;
            }

            if (string.Equals(path, "/app.css", StringComparison.Ordinal))
            {
                WriteResource(response, "ui.app.css", "text/css; charset=utf-8");
                return;
            }

            if (string.Equals(path, "/app.js", StringComparison.Ordinal))
            {
                WriteResource(response, "ui.app.js", "text/javascript; charset=utf-8");
                return;
            }

            if (string.Equals(path, "/favicon.png", StringComparison.Ordinal))
            {
                WriteResource(response, "assets.app.png", "image/png");
                return;
            }

            if (string.Equals(path, "/favicon.ico", StringComparison.Ordinal))
            {
                response.WriteNoContent(204);
                return;
            }

            response.WriteText(404, "not found");
        }

        /// <summary>
        /// 界面用 EventSource 保持一条长连接。所有连接都断开一小段时间后程序退出，
        /// 这样关掉标签页就等于关掉程序，刷新页面时又不会误退。
        /// </summary>
        private void HandleLive(RequestInfo request, Responder response)
        {
            if (!TokenOk(request))
            {
                response.WriteText(401, "unauthorized");
                return;
            }

            lock (_liveness)
            {
                _liveConnections++;
                _everConnected = true;

                if (_idleTimer != null)
                {
                    _idleTimer.Dispose();
                    _idleTimer = null;
                }

                if (_watchdog != null)
                {
                    _watchdog.Dispose();
                    _watchdog = null;
                }
            }

            try
            {
                response.StartEventStream();

                byte[] hello = Encoding.UTF8.GetBytes("event: hello\ndata: {\"ok\":true}\n\n");
                response.WriteEvent(hello);

                while (!_stopped.Wait(LivePingMilliseconds))
                {
                    byte[] ping = Encoding.UTF8.GetBytes(": ping\n\n");
                    response.WriteEvent(ping);
                }
            }
            catch (Exception)
            {
                // 浏览器关掉了标签页或连接被重置。
            }
            finally
            {
                lock (_liveness)
                {
                    _liveConnections--;

                    if (_liveConnections == 0 && _everConnected && !_stopping && ExitWhenClientsDisconnect)
                    {
                        _idleTimer = new Timer(
                            delegate
                            {
                                bool idle;
                                lock (_liveness)
                                {
                                    idle = _liveConnections == 0 && !_stopping;
                                }

                                if (idle)
                                    Shutdown();
                            },
                            null,
                            IdleGraceMilliseconds,
                            Timeout.Infinite);
                    }
                }
            }
        }

        private bool HostAllowed(string host)
        {
            if (string.IsNullOrEmpty(host))
                return false;

            return string.Equals(host, "127.0.0.1:" + _port.ToString(), StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(host, "localhost:" + _port.ToString(), StringComparison.OrdinalIgnoreCase);
        }

        private bool TokenOk(RequestInfo request)
        {
            string header = request.Header("X-Csv-Token");

            if (!string.IsNullOrEmpty(header))
                return FixedTimeEquals(header, _token);

            string query = QueryValue(request.Query, "t");
            return query != null && FixedTimeEquals(query, _token);
        }

        private static bool FixedTimeEquals(string left, string right)
        {
            byte[] leftBytes = Encoding.UTF8.GetBytes(left);
            byte[] rightBytes = Encoding.UTF8.GetBytes(right);

            return CryptographicOperations.FixedTimeEquals(leftBytes, rightBytes);
        }

        private static string QueryValue(string query, string key)
        {
            if (string.IsNullOrEmpty(query))
                return null;

            if (query[0] == '?')
                query = query.Substring(1);

            foreach (string pair in query.Split('&'))
            {
                int separator = pair.IndexOf('=');
                string name = separator < 0 ? pair : pair.Substring(0, separator);

                if (!string.Equals(Uri.UnescapeDataString(name), key, StringComparison.Ordinal))
                    continue;

                if (separator < 0)
                    return "";

                return Uri.UnescapeDataString(pair.Substring(separator + 1).Replace("+", " "));
            }

            return null;
        }

        private static T ReadJson<T>(RequestInfo request) where T : class
        {
            byte[] bytes = ReadBody(request, MaxJsonBody);

            if (bytes.Length == 0)
                throw new JsonException("empty body");

            T value = JsonSerializer.Deserialize<T>(bytes, Json);

            if (value == null)
                throw new JsonException("null body");

            return value;
        }

        private static byte[] ReadBody(RequestInfo request, long maxBytes)
        {
            using (MemoryStream buffer = new MemoryStream())
            {
                byte[] chunk = new byte[64 * 1024];
                Stream input = request.InputStream;
                int read;

                while ((read = input.Read(chunk, 0, chunk.Length)) > 0)
                {
                    if (buffer.Length + read > maxBytes)
                        throw new InvalidOperationException("请求内容太大。");

                    buffer.Write(chunk, 0, read);
                }

                return buffer.ToArray();
            }
        }

        private static object Describe(ConversionResult result)
        {
            return new
            {
                ok = true,
                json = result.Json,
                rowCount = result.RowCount,
                columnCount = result.ColumnCount,
                encodingName = result.EncodingName,
                ignoredColumnCount = result.IgnoredColumnCount,
                headers = result.CsvHeaders
            };
        }

        private static bool IsExpected(Exception ex)
        {
            return ex is ConversionException ||
                   ex is InvalidOperationException ||
                   ex is InvalidDataException ||
                   ex is IOException ||
                   ex is UnauthorizedAccessException ||
                   ex is ArgumentException;
        }

        private static void WriteResource(Responder response, string resourceName, string contentType)
        {
            Assembly assembly = typeof(LocalServer).Assembly;

            using (Stream stream = assembly.GetManifestResourceStream(resourceName))
            {
                if (stream == null)
                {
                    response.WriteText(404, "not found");
                    return;
                }

                using (MemoryStream buffer = new MemoryStream())
                {
                    stream.CopyTo(buffer);
                    response.WriteBytes(200, contentType, buffer.ToArray());
                }
            }
        }

        private static void WriteBadRequest(NetworkStream stream)
        {
            try
            {
                byte[] bytes = Encoding.ASCII.GetBytes(
                    "HTTP/1.1 400 Bad Request\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush();
            }
            catch (Exception)
            {
                // 连接已经断开。
            }
        }

        private const string LaunchPage =
            "<!doctype html><html lang=\"zh-CN\"><head><meta charset=\"utf-8\">" +
            "<title>CSV → JSON 转换器</title><link rel=\"stylesheet\" href=\"/app.css\"></head>" +
            "<body class=\"launch\"><p>这个页面需要从程序打开。</p>" +
            "<p>双击桌面上的「CSV → JSON 转换器」，界面会自动在浏览器里打开。</p></body></html>";

        private sealed class RequestInfo
        {
            public string Method;
            public string Path;
            public string Query;
            public Dictionary<string, string> Headers;
            public Stream InputStream;

            public string Header(string name)
            {
                string value;
                return Headers.TryGetValue(name, out value) ? value : null;
            }
        }

        /// <summary>从 TcpClient 的 NetworkStream 里按行读取请求头，并把多读到的字节留给请求体。</summary>
        private sealed class ClientReader
        {
            private readonly NetworkStream _stream;
            private readonly byte[] _buffer = new byte[8192];
            private int _start;
            private int _end;

            public ClientReader(NetworkStream stream)
            {
                _stream = stream;
            }

            private bool Fill()
            {
                _start = 0;
                _end = _stream.Read(_buffer, 0, _buffer.Length);
                return _end > 0;
            }

            public int Read(byte[] buffer, int offset, int count)
            {
                if (count <= 0)
                    return 0;

                if (_start == _end && !Fill())
                    return 0;

                int n = Math.Min(count, _end - _start);
                Buffer.BlockCopy(_buffer, _start, buffer, offset, n);
                _start += n;
                return n;
            }

            public string ReadLine(int maxBytes)
            {
                List<byte> bytes = new List<byte>();

                while (true)
                {
                    if (_start == _end && !Fill())
                        return bytes.Count == 0 ? null : Encoding.UTF8.GetString(bytes.ToArray());

                    byte b = _buffer[_start++];

                    if (bytes.Count >= maxBytes)
                        throw new IOException("请求头过长。");

                    if (b == (byte)'\n')
                    {
                        int count = bytes.Count;

                        if (count > 0 && bytes[count - 1] == (byte)'\r')
                            count--;

                        return Encoding.UTF8.GetString(bytes.GetRange(0, count).ToArray());
                    }

                    bytes.Add(b);
                }
            }
        }

        /// <summary>请求体流：支持 Content-Length 和 Transfer-Encoding: chunked。</summary>
        private sealed class RequestBodyStream : Stream
        {
            private readonly ClientReader _reader;
            private readonly bool _chunked;
            private long _remaining;
            private long _chunkRemaining;
            private bool _done;

            public RequestBodyStream(ClientReader reader, bool chunked, long contentLength)
            {
                _reader = reader;
                _chunked = chunked;
                _remaining = chunked ? -1 : contentLength;
                _done = !chunked && contentLength == 0;
            }

            public override bool CanRead
            {
                get { return true; }
            }

            public override bool CanSeek
            {
                get { return false; }
            }

            public override bool CanWrite
            {
                get { return false; }
            }

            public override long Length
            {
                get { throw new NotSupportedException(); }
            }

            public override long Position
            {
                get { throw new NotSupportedException(); }
                set { throw new NotSupportedException(); }
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                if (count <= 0 || _done)
                    return 0;

                if (!_chunked)
                {
                    if (_remaining <= 0)
                    {
                        _done = true;
                        return 0;
                    }

                    int want = (int)Math.Min(count, _remaining);
                    int read = _reader.Read(buffer, offset, want);

                    if (read <= 0)
                    {
                        _done = true;
                        return 0;
                    }

                    _remaining -= read;

                    if (_remaining == 0)
                        _done = true;

                    return read;
                }

                while (true)
                {
                    if (_chunkRemaining > 0)
                    {
                        int want = (int)Math.Min(count, _chunkRemaining);
                        int read = _reader.Read(buffer, offset, want);

                        if (read <= 0)
                            throw new IOException("请求体不完整。");

                        _chunkRemaining -= read;

                        if (_chunkRemaining == 0)
                        {
                            string separator = _reader.ReadLine(2);

                            if (separator == null)
                                throw new IOException("请求体不完整。");
                        }

                        return read;
                    }

                    if (_done)
                        return 0;

                    string line = _reader.ReadLine(1024);

                    if (line == null)
                        throw new IOException("请求体不完整。");

                    int semicolon = line.IndexOf(';');
                    if (semicolon >= 0)
                        line = line.Substring(0, semicolon);

                    line = line.Trim();
                    long size;

                    if (!long.TryParse(line, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out size) ||
                        size < 0)
                    {
                        throw new IOException("分块编码无效。");
                    }

                    if (size == 0)
                    {
                        // 读完最后一个空行和可选的 trailer。
                        while (true)
                        {
                            string trailer = _reader.ReadLine(MaxHeaderLineBytes);

                            if (string.IsNullOrEmpty(trailer))
                                break;
                        }

                        _done = true;
                        return 0;
                    }

                    _chunkRemaining = size;
                }
            }

            public override void Flush()
            {
            }

            public override long Seek(long offset, SeekOrigin origin)
            {
                throw new NotSupportedException();
            }

            public override void SetLength(long value)
            {
                throw new NotSupportedException();
            }

            public override void Write(byte[] buffer, int offset, int count)
            {
                throw new NotSupportedException();
            }
        }

        /// <summary>把 HTTP 响应写回客户端；每条连接只处理一个请求，写完就关闭连接。</summary>
        private sealed class Responder
        {
            private readonly NetworkStream _stream;

            public Responder(NetworkStream stream)
            {
                _stream = stream;
            }

            public bool Started { get; private set; }

            public void WriteBytes(int status, string contentType, byte[] bytes)
            {
                StartResponse(status, contentType, bytes.Length, true);

                if (bytes.Length > 0)
                    _stream.Write(bytes, 0, bytes.Length);

                _stream.Flush();
            }

            public void WriteText(int status, string text)
            {
                WriteBytes(status, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(text));
            }

            public void WriteJson(int status, object payload)
            {
                WriteBytes(status, "application/json; charset=utf-8", JsonSerializer.SerializeToUtf8Bytes(payload, Json));
            }

            public void WriteNoContent(int status)
            {
                StartResponse(status, null, null, true);
                _stream.Flush();
            }

            public void StartEventStream()
            {
                StartResponse(200, "text/event-stream", null, false);
                _stream.Flush();
            }

            public void WriteEvent(byte[] data)
            {
                _stream.Write(data, 0, data.Length);
                _stream.Flush();
            }

            public void TryWriteJson(int status, object payload)
            {
                if (Started)
                    return;

                try
                {
                    WriteJson(status, payload);
                }
                catch (Exception)
                {
                    // 响应已经开始或连接已断开。
                }
            }

            private void StartResponse(int status, string contentType, long? contentLength, bool closeConnection)
            {
                if (Started)
                    throw new InvalidOperationException("响应已经发送。");

                Started = true;

                StringBuilder head = new StringBuilder();
                head.Append("HTTP/1.1 ")
                    .Append(status.ToString(CultureInfo.InvariantCulture))
                    .Append(' ')
                    .Append(ReasonPhrase(status))
                    .Append("\r\n");

                if (!string.IsNullOrEmpty(contentType))
                    head.Append("Content-Type: ").Append(contentType).Append("\r\n");

                if (contentLength.HasValue)
                    head.Append("Content-Length: ").Append(contentLength.Value.ToString(CultureInfo.InvariantCulture)).Append("\r\n");

                head.Append("X-Content-Type-Options: nosniff\r\n");
                head.Append("Cache-Control: no-store\r\n");

                if (closeConnection)
                    head.Append("Connection: close\r\n");

                head.Append("\r\n");

                byte[] headBytes = Encoding.ASCII.GetBytes(head.ToString());
                _stream.Write(headBytes, 0, headBytes.Length);
            }

            private static string ReasonPhrase(int status)
            {
                switch (status)
                {
                    case 200:
                        return "OK";
                    case 204:
                        return "No Content";
                    case 400:
                        return "Bad Request";
                    case 401:
                        return "Unauthorized";
                    case 403:
                        return "Forbidden";
                    case 404:
                        return "Not Found";
                    case 405:
                        return "Method Not Allowed";
                    case 500:
                        return "Internal Server Error";
                    default:
                        return "Status";
                }
            }
        }
    }
}
