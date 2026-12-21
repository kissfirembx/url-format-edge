// URL 格式设置 · 桌面剪贴板助手
// 作用：在 Chromium 内核浏览器（EGO / Chrome / Edge / Brave 等）地址栏 Ctrl+C 后，
// 自动把剪贴板中的纯文本 URL 补全为 Microsoft Edge 风格的标题超链接格式。
// 编译：csc (.NET Framework 4.x, C# 5)

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace EdgeUrlFormatHelper
{
    static class Native
    {
        public const uint CF_TEXT = 1;
        public const uint CF_OEMTEXT = 7;
        public const uint CF_UNICODETEXT = 13;
        public const uint CF_LOCALE = 16;
        public const uint GMEM_MOVEABLE = 0x0002;
        public const uint GMEM_ZEROINIT = 0x0040;

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool OpenClipboard(IntPtr hWndNewOwner);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool CloseClipboard();

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool EmptyClipboard();

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr GetClipboardData(uint uFormat);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool IsClipboardFormatAvailable(uint format);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint EnumClipboardFormats(uint format);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint GetClipboardSequenceNumber();

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern uint RegisterClipboardFormat(string lpszFormat);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool AddClipboardFormatListener(IntPtr hwnd);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr GlobalLock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GlobalUnlock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr GlobalFree(IntPtr hMem);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("kernel32.dll")]
        public static extern uint GetACP();

        [DllImport("kernel32.dll")]
        public static extern uint GetOEMCP();

        [DllImport("kernel32.dll")]
        public static extern uint GetUserDefaultLCID();
    }

    class HelperConfig
    {
        public string Mode = "link";          // link | plain
        public bool Enabled = true;           // false = 暂停监听（透传剪贴板）
        public bool ForegroundCheck = true;   // 仅当前台是 Chromium 浏览器时处理
        public bool Debug = false;
        public string[] Browsers = DefaultBrowsers();

        public static string[] DefaultBrowsers()
        {
            return new string[] {
                "msedge", "chrome", "ego", "chromium", "brave", "opera", "vivaldi",
                "arc", "thorium", "yandex", "360chrome", "360se", "qqbrowser",
                "sogouexplorer", "quark", "twinkstar", "twinkster", "centbrowser",
                "epic", "librewolf", "waterfox", "floorp", "zen"
            };
        }

        public HelperConfig Clone()
        {
            HelperConfig c = new HelperConfig();
            c.Mode = this.Mode;
            c.Enabled = this.Enabled;
            c.ForegroundCheck = this.ForegroundCheck;
            c.Debug = this.Debug;
            c.Browsers = this.Browsers == null ? DefaultBrowsers() : (string[])this.Browsers.Clone();
            return c;
        }
    }

    class PageMeta
    {
        public string Title = "";
        public string Description = "";
        public string Keywords = "";
        public string ImageUrl = "";
        public string OgType = "";
        public string FaviconUrl = "";
        public string Debug = "";
        public bool Loading = false;
        public string ReadyState = "";
        public bool Ready = false;
        public bool ActiveTab = false;
    }

    class PendingEvent
    {
        public string Id;
        public string Url;
        public bool Recheck;
        public ManualResetEvent Done;
        public bool Resolved;
        public bool BestActive;
        public int ResolvedAt;
        public PageMeta Meta;
        public readonly HashSet<string> DeliveredClients = new HashSet<string>(StringComparer.Ordinal);
    }

    class BridgeRequest
    {
        public string Method;
        public string Path;
        public string Query;
        public string Body;
    }

    class BridgeResponse
    {
        public int Status;
        public string Reason;
        public byte[] Body;

        public static BridgeResponse Json(int status, string reason, string json)
        {
            BridgeResponse r = new BridgeResponse();
            r.Status = status;
            r.Reason = reason;
            r.Body = Encoding.UTF8.GetBytes(json);
            return r;
        }

        public static BridgeResponse NoContent()
        {
            BridgeResponse r = new BridgeResponse();
            r.Status = 204;
            r.Reason = "No Content";
            r.Body = new byte[0];
            return r;
        }
    }

    class BridgeServer
    {
        public static readonly int Port = ResolvePort();
        private static int ResolvePort()
        {
            int p;
            if (int.TryParse(Environment.GetEnvironmentVariable("EDGE_URL_FORMAT_HELPER_PORT") ?? "", out p) && p > 1024 && p < 65535) return p;
            return 47653;
        }
        private readonly HelperApp _app;
        private TcpListener _listener;
        private Thread _thread;
        private readonly object _lock = new object();
        private PendingEvent _pending;
        private readonly Dictionary<string, DateTime> _suppress = new Dictionary<string, DateTime>(StringComparer.Ordinal);

        public BridgeServer(HelperApp app)
        {
            _app = app;
        }

        public void Start()
        {
            _thread = new Thread(Loop);
            _thread.IsBackground = true;
            _thread.Start();
        }

        private void Loop()
        {
            try
            {
                _listener = new TcpListener(IPAddress.Loopback, Port);
                _listener.Start();
                _app.Log("bridge listening on 127.0.0.1:" + Port);
                while (true)
                {
                    TcpClient client = _listener.AcceptTcpClient();
                    ThreadPool.QueueUserWorkItem(HandleClient, client);
                }
            }
            catch (Exception ex)
            {
                _app.Log("bridge error: " + ex.Message);
            }
        }

        public PendingEvent BeginEvent(string url) { return BeginEvent(url, false); }

        public PendingEvent BeginEvent(string url, bool recheck)
        {
            PendingEvent ev = new PendingEvent();
            ev.Id = Guid.NewGuid().ToString("N");
            ev.Url = url;
            ev.Recheck = recheck;
            ev.Done = new ManualResetEvent(false);
            lock (_lock)
            {
                _pending = ev;
                Monitor.PulseAll(_lock);
            }
            return ev;
        }

        public void EndEvent(PendingEvent ev)
        {
            lock (_lock)
            {
                if (_pending == ev) _pending = null;
            }
        }

        public bool ConsumeSuppressed(string url)
        {
            lock (_lock)
            {
                DateTime exp;
                if (_suppress.TryGetValue(url, out exp))
                {
                    _suppress.Remove(url);
                    if (DateTime.UtcNow <= exp) return true;
                }
            }
            return false;
        }

        private void AddSuppressed(string url)
        {
            lock (_lock)
            {
                DateTime now = DateTime.UtcNow;
                if (_suppress.Count > 32)
                {
                    List<string> dead = new List<string>();
                    foreach (KeyValuePair<string, DateTime> kv in _suppress)
                    {
                        if (kv.Value < now) dead.Add(kv.Key);
                    }
                    for (int i = 0; i < dead.Count; i++) _suppress.Remove(dead[i]);
                }
                _suppress[url] = now.AddSeconds(5);
            }
        }

        private PendingEvent WaitForEvent(int waitSeconds, string clientId)
        {
            DateTime deadline = DateTime.UtcNow.AddSeconds(waitSeconds);
            lock (_lock)
            {
                while (true)
                {
                    if (_pending != null)
                    {
                        // 同一事件向每个浏览器扩展客户端各投递一次（各浏览器独立长轮询）
                        string key = string.IsNullOrEmpty(clientId) ? "__legacy" : clientId;
                        if (_pending.DeliveredClients.Add(key)) return _pending;
                    }
                    int remain = (int)(deadline - DateTime.UtcNow).TotalMilliseconds;
                    if (remain <= 0) return null;
                    Monitor.Wait(_lock, remain);
                }
            }
        }

        private void ResolveEvent(string id, PageMeta meta, bool activeTab)
        {
            lock (_lock)
            {
                if (_pending != null && _pending.Id == id)
                {
                    if (!_pending.Resolved)
                    {
                        _pending.Meta = meta;
                        _pending.Resolved = true;
                        _pending.BestActive = activeTab;
                        _pending.ResolvedAt = Environment.TickCount;
                        if (activeTab) _pending.Done.Set();
                    }
                    else if (activeTab && !_pending.BestActive)
                    {
                        // 同时有多个浏览器返回时，优先活动标签页所在浏览器的结果
                        _pending.Meta = meta;
                        _pending.BestActive = true;
                        _pending.ResolvedAt = Environment.TickCount;
                        _pending.Done.Set();
                    }
                }
            }
        }

        public bool IsEventReady(PendingEvent ev)
        {
            lock (_lock)
            {
                if (!ev.Resolved) return false;
                if (ev.BestActive) return true;
                // 非活动标签页的响应：等 80ms 看是否有活动标签页响应
                int d = unchecked(Environment.TickCount - ev.ResolvedAt);
                return d >= 80;
            }
        }

        public PageMeta GetResolvedMeta(PendingEvent ev)
        {
            lock (_lock)
            {
                return ev.Resolved ? ev.Meta : null;
            }
        }

        private void HandleClient(object state)
        {
            TcpClient client = (TcpClient)state;
            try
            {
                using (client)
                {
                    client.ReceiveTimeout = 5000;
                    client.SendTimeout = 5000;
                    NetworkStream ns = client.GetStream();
                    BridgeRequest req = ReadRequest(ns);
                    if (req == null) return;
                    BridgeResponse resp = Route(req);
                    WriteResponse(ns, resp);
                }
            }
            catch (Exception ex)
            {
                _app.LogDebug("http client: " + ex.Message);
            }
        }

        private static int FindHeaderEnd(byte[] data)
        {
            for (int i = 0; i + 3 < data.Length; i++)
            {
                if (data[i] == 13 && data[i + 1] == 10 && data[i + 2] == 13 && data[i + 3] == 10) return i;
            }
            return -1;
        }

        private static BridgeRequest ReadRequest(NetworkStream ns)
        {
            MemoryStream ms = new MemoryStream();
            byte[] buf = new byte[4096];
            int headerEnd = -1;
            while (ms.Length < 131072)
            {
                int n = ns.Read(buf, 0, buf.Length);
                if (n <= 0) break;
                ms.Write(buf, 0, n);
                byte[] arr = ms.ToArray();
                headerEnd = FindHeaderEnd(arr);
                if (headerEnd >= 0) break;
            }
            if (headerEnd < 0) return null;
            byte[] all = ms.ToArray();
            string head = Encoding.ASCII.GetString(all, 0, headerEnd);
            string[] lines = head.Split(new string[] { "\r\n" }, StringSplitOptions.None);
            if (lines.Length < 1) return null;
            string[] parts = lines[0].Split(' ');
            if (parts.Length < 2) return null;
            string method = parts[0].ToUpperInvariant();
            string target = parts[1];
            string path = target;
            string query = "";
            int qi = target.IndexOf('?');
            if (qi >= 0)
            {
                path = target.Substring(0, qi);
                query = target.Substring(qi + 1);
            }
            int contentLength = 0;
            for (int i = 1; i < lines.Length; i++)
            {
                int ci = lines[i].IndexOf(':');
                if (ci <= 0) continue;
                string name = lines[i].Substring(0, ci).Trim().ToLowerInvariant();
                if (name == "content-length")
                {
                    int.TryParse(lines[i].Substring(ci + 1).Trim(), out contentLength);
                }
            }
            if (contentLength < 0) contentLength = 0;
            if (contentLength > 1048576) return null;
            int bodyStart = headerEnd + 4;
            MemoryStream body = new MemoryStream();
            int have = all.Length - bodyStart;
            if (have > 0)
            {
                int take = Math.Min(have, contentLength);
                body.Write(all, bodyStart, take);
            }
            while (body.Length < contentLength)
            {
                int need = (int)(contentLength - body.Length);
                int n = ns.Read(buf, 0, Math.Min(buf.Length, need));
                if (n <= 0) break;
                body.Write(buf, 0, n);
            }
            BridgeRequest req = new BridgeRequest();
            req.Method = method;
            req.Path = path;
            req.Query = query;
            req.Body = Encoding.UTF8.GetString(body.ToArray());
            return req;
        }

        private static void WriteResponse(NetworkStream ns, BridgeResponse resp)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("HTTP/1.1 ").Append(resp.Status).Append(' ').Append(resp.Reason).Append("\r\n");
            if (resp.Status != 204)
            {
                sb.Append("Content-Type: application/json; charset=utf-8\r\n");
            }
            sb.Append("Content-Length: ").Append(resp.Body == null ? 0 : resp.Body.Length).Append("\r\n");
            sb.Append("Access-Control-Allow-Origin: *\r\n");
            sb.Append("Access-Control-Allow-Methods: GET, POST, OPTIONS\r\n");
            sb.Append("Access-Control-Allow-Headers: Content-Type\r\n");
            sb.Append("Access-Control-Allow-Private-Network: true\r\n");
            sb.Append("Cache-Control: no-store\r\n");
            sb.Append("Connection: close\r\n\r\n");
            byte[] head = Encoding.ASCII.GetBytes(sb.ToString());
            ns.Write(head, 0, head.Length);
            if (resp.Body != null && resp.Body.Length > 0) ns.Write(resp.Body, 0, resp.Body.Length);
            ns.Flush();
        }

        private static string GetQueryValue(string query, string key)
        {
            if (string.IsNullOrEmpty(query)) return "";
            string[] pairs = query.Split('&');
            for (int i = 0; i < pairs.Length; i++)
            {
                int eq = pairs[i].IndexOf('=');
                string k = eq >= 0 ? pairs[i].Substring(0, eq) : pairs[i];
                string v = eq >= 0 ? pairs[i].Substring(eq + 1) : "";
                if (string.Equals(k, key, StringComparison.OrdinalIgnoreCase)) return Uri.UnescapeDataString(v.Replace('+', ' '));
            }
            return "";
        }

        private BridgeResponse Route(BridgeRequest req)
        {
            if (req.Method == "OPTIONS") return BridgeResponse.NoContent();

            if (req.Path == "/status" && req.Method == "GET")
            {
                HelperConfig cfg = _app.GetConfig();
                return BridgeResponse.Json(200, "OK", _app.BuildStatusJson(cfg));
            }

            if (req.Path == "/events" && req.Method == "GET")
            {
                int wait = 20;
                int.TryParse(GetQueryValue(req.Query, "wait"), out wait);
                if (wait < 1) wait = 1;
                if (wait > 25) wait = 25;
                string clientId = GetQueryValue(req.Query, "client");
                PendingEvent ev = WaitForEvent(wait, clientId);
                if (ev == null) return BridgeResponse.NoContent();
                string json = "{\"id\":\"" + JsonEscape(ev.Id) + "\",\"url\":\"" + JsonEscape(ev.Url) + "\",\"recheck\":" + (ev.Recheck ? "true" : "false") + "}";
                return BridgeResponse.Json(200, "OK", json);
            }

            if (req.Path == "/config" && req.Method == "POST")
            {
                try
                {
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    Dictionary<string, object> d = ser.DeserializeObject(req.Body) as Dictionary<string, object>;
                    if (d != null)
                    {
                        object mv;
                        if (d.TryGetValue("mode", out mv) && mv != null)
                        {
                            string mode = mv.ToString().ToLowerInvariant();
                            if (mode == "link" || mode == "plain") _app.SetModeFromBridge(mode);
                        }
                    }
                }
                catch (Exception ex)
                {
                    _app.LogDebug("config parse: " + ex.Message);
                }
                HelperConfig cfg = _app.GetConfig();
                return BridgeResponse.Json(200, "OK", _app.BuildStatusJson(cfg));
            }

            if (req.Path == "/suppress" && req.Method == "POST")
            {
                try
                {
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    Dictionary<string, object> d = ser.DeserializeObject(req.Body) as Dictionary<string, object>;
                    if (d != null)
                    {
                        object uv;
                        if (d.TryGetValue("url", out uv) && uv != null)
                        {
                            string u = uv.ToString();
                            if (!string.IsNullOrEmpty(u)) AddSuppressed(u);
                        }
                    }
                }
                catch (Exception ex)
                {
                    _app.LogDebug("suppress parse: " + ex.Message);
                }
                return BridgeResponse.Json(200, "OK", "{\"ok\":true}");
            }

            if (req.Path == "/resolve" && req.Method == "POST")
            {
                try
                {
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    Dictionary<string, object> d = ser.DeserializeObject(req.Body) as Dictionary<string, object>;
                    if (d == null) return BridgeResponse.Json(400, "Bad Request", "{\"ok\":false}");
                    string id = GetStr(d, "id");
                    PageMeta meta = new PageMeta();
                    object mv;
                    if (d.TryGetValue("meta", out mv) && mv is Dictionary<string, object>)
                    {
                        Dictionary<string, object> md = (Dictionary<string, object>)mv;
                        meta.Title = GetStr(md, "title");
                        meta.Description = GetStr(md, "description");
                        meta.Keywords = GetStr(md, "keywords");
                        meta.ImageUrl = GetStr(md, "image_url");
                        meta.OgType = GetStr(md, "og_type");
                        meta.FaviconUrl = GetStr(md, "favicon_url");
                        meta.Debug = GetStr(md, "debug");
                        object bv;
                        if (md.TryGetValue("loading", out bv) && bv is bool) meta.Loading = (bool)bv;
                        meta.ReadyState = GetStr(md, "readyState");
                        if (md.TryGetValue("ready", out bv) && bv is bool) meta.Ready = (bool)bv;
                        if (md.TryGetValue("activeTab", out bv) && bv is bool) meta.ActiveTab = (bool)bv;
                    }
                    string topTitle = GetStr(d, "title");
                    if (!string.IsNullOrEmpty(topTitle)) meta.Title = topTitle;
                    bool active = false;
                    object av;
                    if (d.TryGetValue("active", out av) && av is bool) active = (bool)av;
                    if (!string.IsNullOrEmpty(id))
                    {
                        ResolveEvent(id, meta, active);
                        return BridgeResponse.Json(200, "OK", "{\"ok\":true}");
                    }
                }
                catch (Exception ex)
                {
                    _app.LogDebug("resolve parse: " + ex.Message);
                }
                return BridgeResponse.Json(400, "Bad Request", "{\"ok\":false}");
            }

            return BridgeResponse.Json(404, "Not Found", "{\"ok\":false}");
        }

        private static string GetStr(Dictionary<string, object> d, string key)
        {
            if (d == null) return "";
            object v;
            if (d.TryGetValue(key, out v) && v != null) return v.ToString();
            return "";
        }

        public static string JsonEscape(string s)
        {
            if (s == null) return "";
            StringBuilder sb = new StringBuilder(s.Length + 16);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '<': sb.Append("\\u003C"); break;
                    // Edge 实测只转义 '<'（防 HTML 注入），不转义 '>'
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("X4"));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }
    }

    static class ClipboardFormat
    {
        public static readonly uint FmtHtml = Native.RegisterClipboardFormat("HTML Format");
        public static readonly uint FmtLinkPreview = Native.RegisterClipboardFormat("Link Preview Format");
        public static readonly uint FmtTitled = Native.RegisterClipboardFormat("Titled Hyperlink Format");
    }

    static class ClipboardHelper
    {
        private static bool PutFormat(uint fmt, byte[] data)
        {
            IntPtr h = Native.GlobalAlloc(Native.GMEM_MOVEABLE | Native.GMEM_ZEROINIT, new UIntPtr((uint)data.Length));
            if (h == IntPtr.Zero) return false;
            IntPtr p = Native.GlobalLock(h);
            if (p == IntPtr.Zero)
            {
                Native.GlobalFree(h);
                return false;
            }
            try
            {
                Marshal.Copy(data, 0, p, data.Length);
            }
            finally
            {
                Native.GlobalUnlock(h);
            }
            IntPtr r = Native.SetClipboardData(fmt, h);
            if (r == IntPtr.Zero)
            {
                Native.GlobalFree(h);
                return false;
            }
            return true;
        }

        // 读取剪贴板：仅当它只含纯文本类格式（UNICODETEXT/LOCALE/TEXT/OEMTEXT）且内容为单个 http(s)/file URL 时返回 URL
        public static string ReadPlainUrl(out uint seq)
        {
            seq = 0;
            for (int attempt = 0; attempt < 6; attempt++)
            {
                if (!Native.OpenClipboard(IntPtr.Zero))
                {
                    Thread.Sleep(15);
                    continue;
                }
                try
                {
                    seq = Native.GetClipboardSequenceNumber();
                    if (!Native.IsClipboardFormatAvailable(Native.CF_UNICODETEXT)) return null;
                    uint f = 0;
                    int count = 0;
                    while (true)
                    {
                        f = Native.EnumClipboardFormats(f);
                        if (f == 0) break;
                        count++;
                        if (count > 64) return null;
                        if (f == Native.CF_UNICODETEXT || f == Native.CF_LOCALE || f == Native.CF_TEXT || f == Native.CF_OEMTEXT) continue;
                        // 出现了 HTML Format / Titled / Link Preview 或任何其他富格式：不是地址栏纯文本复制
                        return null;
                    }
                    IntPtr h = Native.GetClipboardData(Native.CF_UNICODETEXT);
                    if (h == IntPtr.Zero) return null;
                    IntPtr p = Native.GlobalLock(h);
                    if (p == IntPtr.Zero) return null;
                    string text;
                    try
                    {
                        text = Marshal.PtrToStringUni(p);
                    }
                    finally
                    {
                        Native.GlobalUnlock(h);
                    }
                    if (string.IsNullOrEmpty(text)) return null;
                    text = text.Trim();
                    if (text.Length < 7 || text.Length > 8192) return null;
                    for (int i = 0; i < text.Length; i++)
                    {
                        char c = text[i];
                        if (char.IsWhiteSpace(c) || char.IsControl(c)) return null;
                    }
                    Uri uri;
                    if (!Uri.TryCreate(text, UriKind.Absolute, out uri)) return null;
                    string scheme = uri.Scheme.ToLowerInvariant();
                    if (scheme != "http" && scheme != "https" && scheme != "file") return null;
                    if (scheme == "file" && !uri.IsFile) return null;
                    return text;
                }
                finally
                {
                    Native.CloseClipboard();
                }
            }
            return null;
        }

        public static string DescribeFormats()
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (!Native.OpenClipboard(IntPtr.Zero))
                {
                    Thread.Sleep(10);
                    continue;
                }
                try
                {
                    StringBuilder sb = new StringBuilder();
                    uint f = 0;
                    int count = 0;
                    while (true)
                    {
                        f = Native.EnumClipboardFormats(f);
                        if (f == 0) break;
                        count++;
                        if (count > 64) break;
                        if (sb.Length > 0) sb.Append(',');
                        sb.Append(f);
                    }
                    return sb.ToString();
                }
                finally
                {
                    Native.CloseClipboard();
                }
            }
            return "";
        }

        // 校验剪贴板是否仍是我们写入的那份增强链接（未被用户后续复制覆盖）
        public static bool IsOurEnhancedClipboard(string url, uint seq)
        {
            if (Native.GetClipboardSequenceNumber() != seq) return false;
            if (!Native.OpenClipboard(IntPtr.Zero)) return false;
            try
            {
                if (!Native.IsClipboardFormatAvailable(Native.CF_UNICODETEXT)) return false;
                if (!Native.IsClipboardFormatAvailable(ClipboardFormat.FmtTitled)) return false;
                if (!Native.IsClipboardFormatAvailable(ClipboardFormat.FmtLinkPreview)) return false;
                IntPtr h = Native.GetClipboardData(Native.CF_UNICODETEXT);
                if (h == IntPtr.Zero) return false;
                IntPtr p = Native.GlobalLock(h);
                if (p == IntPtr.Zero) return false;
                string text;
                try { text = Marshal.PtrToStringUni(p); }
                finally { Native.GlobalUnlock(h); }
                return text != null && string.Equals(text.Trim(), url, StringComparison.Ordinal);
            }
            finally
            {
                Native.CloseClipboard();
            }
        }

        public static bool WriteUrl(string url, string mode, byte[] cfHtml, byte[] linkPreviewJson)
        {
            bool opened = false;
            for (int i = 0; i < 8; i++)
            {
                if (Native.OpenClipboard(IntPtr.Zero))
                {
                    opened = true;
                    break;
                }
                Thread.Sleep(15);
            }
            if (!opened) return false;
            try
            {
                Native.EmptyClipboard();
                Encoding acp = Encoding.GetEncoding((int)Native.GetACP());
                Encoding oem = Encoding.GetEncoding((int)Native.GetOEMCP());
                bool ok = true;
                ok &= PutFormat(Native.CF_UNICODETEXT, Encoding.Unicode.GetBytes(url + "\0"));
                ok &= PutFormat(Native.CF_LOCALE, BitConverter.GetBytes((uint)Native.GetUserDefaultLCID()));
                ok &= PutFormat(Native.CF_TEXT, acp.GetBytes(url + "\0"));
                ok &= PutFormat(Native.CF_OEMTEXT, oem.GetBytes(url + "\0"));
                if (mode == "link") ok &= PutFormat(ClipboardFormat.FmtHtml, cfHtml);
                ok &= PutFormat(ClipboardFormat.FmtLinkPreview, linkPreviewJson);
                ok &= PutFormat(ClipboardFormat.FmtTitled, cfHtml);
                return ok;
            }
            finally
            {
                Native.CloseClipboard();
            }
        }
    }

    class ClipboardWindow : NativeWindow, IDisposable
    {
        private const int WM_CLIPBOARDUPDATE = 0x031D;
        public event Action ClipboardUpdated;

        public ClipboardWindow()
        {
            CreateHandle(new CreateParams());
            Native.AddClipboardFormatListener(this.Handle);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_CLIPBOARDUPDATE && ClipboardUpdated != null)
            {
                try { ClipboardUpdated(); } catch { }
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            try { Native.RemoveClipboardFormatListener(this.Handle); } catch { }
            try { DestroyHandle(); } catch { }
        }
    }

    class HelperApp : ApplicationContext
    {
        public static readonly string AppDir = ResolveAppDir();
        public static readonly string ConfigPath = Path.Combine(AppDir, "config.json");
        public static readonly string LogPath = Path.Combine(AppDir, "helper.log");

        private readonly object _configLock = new object();
        private HelperConfig _config;
        private readonly ClipboardWindow _clipWindow;
        private readonly System.Windows.Forms.Timer _debounce;
        private readonly System.Windows.Forms.Timer _uiTimer;
        private readonly NotifyIcon _trayIcon;
        private readonly ContextMenuStrip _menu;
        private readonly ToolStripMenuItem _statusItem;
        private readonly ToolStripMenuItem _pauseItem;
        private readonly Icon _iconOwned;
        private BridgeServer _bridge;
        private int _ignoreStart = unchecked(Environment.TickCount - 10000);
        private string _lastTrayKey = "";
        private int _resolveGeneration = 0;
        private readonly object _ownedLock = new object();
        private uint _ownedSeq = 0;
        private string _ownedUrl = "";
        private string _ownedTitle = "";

        private static string ResolveAppDir()
        {
            string env = Environment.GetEnvironmentVariable("EDGE_URL_FORMAT_HELPER_HOME");
            if (!string.IsNullOrEmpty(env)) return env;
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EdgeUrlFormatHelper");
        }

        public HelperApp()
        {
            try { Directory.CreateDirectory(AppDir); } catch { }
            _config = LoadConfig();
            if (!File.Exists(ConfigPath))
            {
                // 首次运行写出默认配置，方便用户按需增删浏览器进程名
                SaveConfig(_config);
            }
            Log("helper starting, config=" + ConfigPath + ", mode=" + _config.Mode + ", enabled=" + _config.Enabled);

            _iconOwned = LoadTrayIcon();
            _menu = new ContextMenuStrip();
            _statusItem = new ToolStripMenuItem("当前模式：加载中");
            _statusItem.Enabled = false;
            _pauseItem = new ToolStripMenuItem("暂停监听（透传剪贴板）");
            _pauseItem.Click += delegate { TogglePause(); };
            ToolStripMenuItem openItem = new ToolStripMenuItem("打开配置文件夹");
            openItem.Click += delegate { OpenConfigFolder(); };
            ToolStripMenuItem exitItem = new ToolStripMenuItem("退出");
            exitItem.Click += delegate { ExitApp(); };
            _menu.Items.Add(_statusItem);
            _menu.Items.Add(_pauseItem);
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(openItem);
            _menu.Items.Add(exitItem);

            _trayIcon = new NotifyIcon();
            _trayIcon.Icon = _iconOwned != null ? _iconOwned : SystemIcons.Application;
            _trayIcon.Text = "URL 格式设置助手";
            _trayIcon.ContextMenuStrip = _menu;
            _trayIcon.Visible = true;
            _trayIcon.DoubleClick += delegate { OpenConfigFolder(); };

            _clipWindow = new ClipboardWindow();
            _clipWindow.ClipboardUpdated += OnClipboardUpdated;

            _debounce = new System.Windows.Forms.Timer();
            _debounce.Interval = 25;
            _debounce.Tick += OnDebounceTick;

            _uiTimer = new System.Windows.Forms.Timer();
            _uiTimer.Interval = 500;
            _uiTimer.Tick += delegate { UpdateTrayStatus(); };
            _uiTimer.Start();

            UpdateTrayStatus();

            _bridge = new BridgeServer(this);
            _bridge.Start();
        }

        private static Icon LoadTrayIcon()
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                using (Stream s = asm.GetManifestResourceStream("app.ico"))
                {
                    if (s != null) return new Icon(s);
                }
            }
            catch { }
            return null;
        }

        public HelperConfig GetConfig()
        {
            lock (_configLock)
            {
                return _config.Clone();
            }
        }

        public void Log(string msg)
        {
            try
            {
                if (File.Exists(LogPath) && new FileInfo(LogPath).Length > 524288)
                {
                    File.Delete(LogPath);
                }
                File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + msg + "\r\n", Encoding.UTF8);
            }
            catch { }
        }

        public void LogDebug(string msg)
        {
            HelperConfig c;
            lock (_configLock) { c = _config.Clone(); }
            if (c.Debug) Log("[debug] " + msg);
        }

        private HelperConfig LoadConfig()
        {
            HelperConfig c = new HelperConfig();
            try
            {
                if (!File.Exists(ConfigPath)) return c;
                string text = File.ReadAllText(ConfigPath, Encoding.UTF8);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                Dictionary<string, object> d = ser.DeserializeObject(text) as Dictionary<string, object>;
                if (d == null) return c;
                object v;
                if (d.TryGetValue("mode", out v) && v != null)
                {
                    string m = v.ToString().ToLowerInvariant();
                    if (m == "plain" || m == "link") c.Mode = m;
                }
                if (d.TryGetValue("enabled", out v) && v is bool) c.Enabled = (bool)v;
                if (d.TryGetValue("foregroundCheck", out v) && v is bool) c.ForegroundCheck = (bool)v;
                if (d.TryGetValue("debug", out v) && v is bool) c.Debug = (bool)v;
                if (d.TryGetValue("browsers", out v) && v is object[])
                {
                    object[] arr = (object[])v;
                    List<string> list = new List<string>();
                    for (int i = 0; i < arr.Length; i++)
                    {
                        if (arr[i] != null)
                        {
                            string s = arr[i].ToString().Trim().ToLowerInvariant();
                            if (s.EndsWith(".exe")) s = s.Substring(0, s.Length - 4);
                            if (s.Length > 0) list.Add(s);
                        }
                    }
                    if (list.Count > 0) c.Browsers = list.ToArray();
                }
            }
            catch (Exception ex)
            {
                Log("load config error: " + ex.Message);
            }
            return c;
        }

        private void SaveConfig(HelperConfig c)
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.Append("{\r\n");
                sb.Append("  \"mode\": \"").Append(BridgeServer.JsonEscape(c.Mode)).Append("\",\r\n");
                sb.Append("  \"enabled\": ").Append(c.Enabled ? "true" : "false").Append(",\r\n");
                sb.Append("  \"foregroundCheck\": ").Append(c.ForegroundCheck ? "true" : "false").Append(",\r\n");
                sb.Append("  \"debug\": ").Append(c.Debug ? "true" : "false").Append(",\r\n");
                sb.Append("  \"browsers\": [");
                for (int i = 0; i < c.Browsers.Length; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append('"').Append(BridgeServer.JsonEscape(c.Browsers[i])).Append('"');
                }
                sb.Append("]\r\n}\r\n");
                File.WriteAllText(ConfigPath, sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                Log("save config error: " + ex.Message);
            }
        }

        public void SetModeFromBridge(string mode)
        {
            lock (_configLock)
            {
                if (_config.Mode == mode) return;
                _config.Mode = mode;
                SaveConfig(_config);
                Log("mode changed via bridge: " + mode);
            }
        }

        public string BuildStatusJson(HelperConfig cfg)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("{\"ok\":true,\"running\":true,\"helper\":true,\"version\":\"1.0.0\",\"pid\":");
            sb.Append(Process.GetCurrentProcess().Id);
            sb.Append(",\"mode\":\"").Append(cfg.Mode).Append("\",\"enabled\":").Append(cfg.Enabled ? "true" : "false").Append("}");
            return sb.ToString();
        }

        private void UpdateTrayStatus()
        {
            HelperConfig c = GetConfig();
            string key = (c.Enabled ? "on:" : "off:") + c.Mode;
            if (key == _lastTrayKey) return;
            _lastTrayKey = key;
            _statusItem.Text = !c.Enabled ? "已暂停（透传剪贴板）" : ("当前模式：" + (c.Mode == "plain" ? "纯文本" : "链接（标题超链接）"));
            _pauseItem.Checked = !c.Enabled;
            string tip = "URL 格式设置助手 - " + (!c.Enabled ? "已暂停" : (c.Mode == "plain" ? "纯文本模式" : "链接模式"));
            if (tip.Length > 63) tip = tip.Substring(0, 63);
            _trayIcon.Text = tip;
        }

        private void TogglePause()
        {
            lock (_configLock)
            {
                _config.Enabled = !_config.Enabled;
                SaveConfig(_config);
                Log("enabled=" + _config.Enabled);
            }
            UpdateTrayStatus();
        }

        private void OpenConfigFolder()
        {
            try
            {
                Directory.CreateDirectory(AppDir);
                Process.Start("explorer.exe", AppDir);
            }
            catch { }
        }

        private void ExitApp()
        {
            try { _debounce.Stop(); _uiTimer.Stop(); } catch { }
            try { _clipWindow.Dispose(); } catch { }
            try { _trayIcon.Visible = false; _trayIcon.Dispose(); } catch { }
            try { _menu.Dispose(); } catch { }
            try { if (_iconOwned != null) _iconOwned.Dispose(); } catch { }
            ExitThread();
        }

        private static bool ElapsedLessThan(int startTick, int ms)
        {
            int d = unchecked(Environment.TickCount - startTick);
            return d >= 0 && d < ms;
        }

        private void OnClipboardUpdated()
        {
            if (ElapsedLessThan(_ignoreStart, 350)) return;
            _debounce.Stop();
            _debounce.Start();
        }

        private void OnDebounceTick(object sender, EventArgs e)
        {
            _debounce.Stop();
            HelperConfig cfg = GetConfig();
            if (!cfg.Enabled) return;
            uint seq;
            string url = ClipboardHelper.ReadPlainUrl(out seq);
            if (string.IsNullOrEmpty(url))
            {
                if (cfg.Debug) LogDebug("clipboard skipped, formats=" + ClipboardHelper.DescribeFormats());
                return;
            }
            if (_bridge.ConsumeSuppressed(url))
            {
                LogDebug("suppressed extension plain copy");
                return;
            }
            if (cfg.ForegroundCheck)
            {
                string proc = GetForegroundProcessName();
                if (!IsAllowedProcess(proc, cfg.Browsers))
                {
                    LogDebug("skip foreground process: " + proc);
                    return;
                }
            }
            string capturedUrl = url;
            uint capturedSeq = seq;
            ThreadPool.QueueUserWorkItem(delegate { ProcessUrl(capturedUrl, capturedSeq); });
        }

        private static string GetForegroundProcessName()
        {
            try
            {
                IntPtr hwnd = Native.GetForegroundWindow();
                if (hwnd == IntPtr.Zero) return "";
                uint pid;
                Native.GetWindowThreadProcessId(hwnd, out pid);
                if (pid == 0) return "";
                using (Process p = Process.GetProcessById((int)pid))
                {
                    return p.ProcessName.ToLowerInvariant();
                }
            }
            catch { return ""; }
        }

        private static bool IsAllowedProcess(string proc, string[] browsers)
        {
            if (string.IsNullOrEmpty(proc)) return false;
            for (int i = 0; i < browsers.Length; i++)
            {
                if (string.Equals(proc, browsers[i], StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private void ProcessUrl(string url, uint seq)
        {
            try
            {
                if (Native.GetClipboardSequenceNumber() != seq) return;
                Uri uri;
                if (!Uri.TryCreate(url, UriKind.Absolute, out uri)) return;
                HelperConfig cfg = GetConfig();
                if (!cfg.Enabled) return;

                int gen;
                lock (_ownedLock)
                {
                    gen = ++_resolveGeneration;
                    _ownedSeq = 0;
                    _ownedUrl = "";
                    _ownedTitle = "";
                }
                PageMeta meta = ResolveMeta(url, uri, true, false, 800);
                if (Native.GetClipboardSequenceNumber() != seq) return;
                if (!IsGenerationActive(gen)) return;

                string title = meta.Title;
                // 页面尚未加载完时先不写半成品链接（剪贴板保持原样），由后续复核在页面完成后写入正确标题
                bool notReady = meta.Loading || (meta.ReadyState.Length > 0 && meta.ReadyState != "complete");
                if (notReady)
                {
                    LogDebug("defer write: page not ready state=" + meta.ReadyState + " loading=" + meta.Loading + " titleLen=" + (title ?? "").Length);
                }
                else
                {
                    if (string.IsNullOrEmpty(title)) title = FallbackTitle(uri);
                    WriteEnhanced(url, uri, meta, title, gen, false);
                }
                ScheduleRechecks(gen, uri, url, notReady ? "" : title);
            }
            catch (Exception ex)
            {
                Log("process error: " + ex.Message);
            }
        }

        private bool IsGenerationActive(int gen)
        {
            lock (_ownedLock) { return gen == _resolveGeneration; }
        }

        private bool IsStillOwned(int gen, string url)
        {
            uint seq;
            lock (_ownedLock)
            {
                if (gen != _resolveGeneration || _ownedUrl != url || _ownedSeq == 0) return false;
                seq = _ownedSeq;
            }
            return ClipboardHelper.IsOurEnhancedClipboard(url, seq);
        }

        private bool WriteEnhanced(string url, Uri uri, PageMeta meta, string title, int gen, bool recheck)
        {
            HelperConfig cfg = GetConfig();
            if (!cfg.Enabled) return false;
            string json = BuildLinkPreviewJson(url, uri, meta, title, cfg.Mode);
            byte[] cfHtml = BuildCfHtml(url, title);
            byte[] jsonBytes = ConcatNul(Encoding.UTF8.GetBytes(json));
            _ignoreStart = Environment.TickCount;
            bool ok = ClipboardHelper.WriteUrl(url, cfg.Mode, cfHtml, jsonBytes);
            if (!ok)
            {
                Log("clipboard write failed for host=" + SafeHost(uri));
                return false;
            }
            lock (_ownedLock)
            {
                if (gen == _resolveGeneration)
                {
                    _ownedSeq = Native.GetClipboardSequenceNumber();
                    _ownedUrl = url;
                    _ownedTitle = title;
                }
            }
            LogDebug((recheck ? "recheck update" : "enhanced") + " host=" + SafeHost(uri) + " mode=" + cfg.Mode + " titleLen=" + title.Length);
            return true;
        }

        // 页面刚打开/刷新时标题与翻译结果会晚到：短时间内复核，只有剪贴板仍是我们写入的内容才静默更新
        private void ScheduleRechecks(int gen, Uri uri, string url, string initialTitle)
        {
            int[] delays = new int[] { 250, 600, 1100, 1800, 2800, 4200, 6000, 8000 };
            Task.Factory.StartNew(delegate
            {
                int prev = 0;
                string best = initialTitle ?? "";
                bool written = !string.IsNullOrEmpty(best);
                for (int i = 0; i < delays.Length; i++)
                {
                    try
                    {
                        Thread.Sleep(delays[i] - prev);
                        prev = delays[i];
                        if (!IsGenerationActive(gen)) return;
                        if (written)
                        {
                            if (!IsStillOwned(gen, url)) return;
                        }
                        else
                        {
                            uint s;
                            if (ClipboardHelper.ReadPlainUrl(out s) != url) return;
                        }
                        PageMeta m = ResolveMeta(url, uri, false, true, 500);
                        if (m == null || string.IsNullOrEmpty(m.Title)) continue;
                        if (!IsGenerationActive(gen)) return;
                        if (written)
                        {
                            if (!IsStillOwned(gen, url)) return;
                            if (string.Equals(m.Title, best, StringComparison.Ordinal)) continue;
                            if (WriteEnhanced(url, uri, m, m.Title, gen, true)) best = m.Title;
                        }
                        else
                        {
                            uint s;
                            if (ClipboardHelper.ReadPlainUrl(out s) != url) return;
                            if (WriteEnhanced(url, uri, m, m.Title, gen, true))
                            {
                                written = true;
                                best = m.Title;
                                LogDebug("deferred write completed after load");
                            }
                        }
                    }
                    catch { /* 复核失败不影响已有结果 */ }
                }
            });
        }

        private static string SafeHost(Uri uri)
        {
            try { return uri.IsFile ? "file" : uri.Host; } catch { return ""; }
        }

        private static byte[] ConcatNul(byte[] data)
        {
            byte[] outBytes = new byte[data.Length + 1];
            Buffer.BlockCopy(data, 0, outBytes, 0, data.Length);
            outBytes[data.Length] = 0;
            return outBytes;
        }

        private PageMeta ResolveMeta(string url, Uri uri, bool allowFetch, bool recheck, int maxWaitMs)
        {
            // 与等待扩展返回并行抓取网页，避免扩展不在线时多等
            int t0 = Environment.TickCount;
            Task<PageMeta> fetchTask = null;
            if (allowFetch)
            {
                fetchTask = Task.Factory.StartNew<PageMeta>(delegate { return FetchOwnMeta(uri); });
            }
            PendingEvent ev = _bridge.BeginEvent(url, recheck);
            try
            {
                int waited = 0;
                PageMeta m = null;
                while (waited < maxWaitMs)
                {
                    if (_bridge.IsEventReady(ev))
                    {
                        m = _bridge.GetResolvedMeta(ev);
                        break;
                    }
                    // 扩展迟迟未连上时，自己抓取已完成就尽早回落，不必死等满 800ms
                    if (allowFetch && waited >= 360 && fetchTask.IsCompleted) break;
                    Thread.Sleep(15);
                    waited += 15;
                }
                if (m == null) m = _bridge.GetResolvedMeta(ev);
                if (m != null)
                {
                    if (!recheck && string.IsNullOrEmpty(m.Title)) m.Title = FallbackTitle(uri);
                    int extMs = unchecked(Environment.TickCount - t0);
                    string dbg = m.Debug ?? "";
                    if (dbg.Length > 700) dbg = dbg.Substring(0, 700) + "...";
                    LogDebug("resolve source=extension waitMs=" + extMs + " titleLen=" + (m.Title ?? "").Length + (recheck ? " recheck=true" : "") + " debug=" + dbg);
                    return m;
                }
            }
            finally
            {
                _bridge.EndEvent(ev);
            }
            if (!allowFetch)
            {
                if (recheck) LogDebug("recheck no extension result");
                return null;
            }
            PageMeta fetched = null;
            try
            {
                if (fetchTask.Wait(1400)) fetched = fetchTask.Result;
            }
            catch { }
            if (fetched == null) fetched = new PageMeta();
            if (string.IsNullOrEmpty(fetched.Title)) fetched.Title = FallbackTitle(uri);
            int totalMs = unchecked(Environment.TickCount - t0);
            LogDebug("resolve source=self-fetch waitMs=" + totalMs + " titleLen=" + fetched.Title.Length);
            return fetched;
        }

        private static string FallbackTitle(Uri uri)
        {
            if (uri.IsFile)
            {
                string name = Path.GetFileName(uri.LocalPath);
                return string.IsNullOrEmpty(name) ? uri.AbsoluteUri : name;
            }
            return string.IsNullOrEmpty(uri.Host) ? uri.AbsoluteUri : uri.Host;
        }

        private PageMeta FetchOwnMeta(Uri uri)
        {
            PageMeta meta = new PageMeta();
            try
            {
                if (uri.IsFile)
                {
                    string path = uri.LocalPath;
                    if (File.Exists(path))
                    {
                        FileInfo fi = new FileInfo(path);
                        if (fi.Length <= 1048576)
                        {
                            byte[] bytes = File.ReadAllBytes(path);
                            string html = Encoding.UTF8.GetString(bytes);
                            ParseHtmlMeta(html, uri.AbsoluteUri, meta);
                        }
                    }
                    return meta;
                }
                if (uri.Scheme != "http" && uri.Scheme != "https") return meta;

                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(uri);
                req.Timeout = 1000;
                req.ReadWriteTimeout = 1000;
                req.AllowAutoRedirect = true;
                req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/158.0.0.0 Safari/537.36";
                req.Accept = "text/html,application/xhtml+xml;q=0.9,*/*;q=0.5";
                req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    string ct = resp.ContentType ?? "";
                    if (ct.Length > 0 &&
                        ct.IndexOf("html", StringComparison.OrdinalIgnoreCase) < 0 &&
                        ct.IndexOf("xml", StringComparison.OrdinalIgnoreCase) < 0 &&
                        ct.IndexOf("text/plain", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        return meta;
                    }
                    string baseUrl = resp.ResponseUri != null ? resp.ResponseUri.AbsoluteUri : uri.AbsoluteUri;
                    string html = "";
                    using (Stream s = resp.GetResponseStream())
                    {
                        MemoryStream ms = new MemoryStream();
                        byte[] buf = new byte[8192];
                        int total = 0;
                        while (total < 400000)
                        {
                            int n = s.Read(buf, 0, buf.Length);
                            if (n <= 0) break;
                            int take = Math.Min(n, 400000 - total);
                            ms.Write(buf, 0, take);
                            total += take;
                        }
                        byte[] bytes = ms.ToArray();
                        html = DecodeHtml(bytes, resp.CharacterSet);
                    }
                    ParseHtmlMeta(html, baseUrl, meta);
                }
            }
            catch (Exception ex)
            {
                LogDebug("fetch meta failed host=" + SafeHost(uri) + ": " + ex.Message);
            }
            return meta;
        }

        private static string SniffMetaCharset(byte[] bytes)
        {
            int n = Math.Min(bytes.Length, 4096);
            string head = Encoding.ASCII.GetString(bytes, 0, n);
            Match m = Regex.Match(head,
                "<meta[^>]+charset\\s*=\\s*[\"']?\\s*([A-Za-z0-9._-]+)",
                RegexOptions.IgnoreCase);
            if (m.Success) return m.Groups[1].Value;
            return "";
        }

        private static string DecodeHtml(byte[] bytes, string charset)
        {
            string use = SniffMetaCharset(bytes);
            if (string.IsNullOrEmpty(use)) use = (charset ?? "").Trim().Trim('"');
            string low = use.ToLowerInvariant();
            // Python http.server 等对 text/html 默认回退 ISO-8859-1；现代网页无声明时按 UTF-8 处理
            if (string.IsNullOrEmpty(low) || low == "iso-8859-1" || low == "latin1" || low == "latin-1" || low == "windows-1252" || low == "us-ascii")
            {
                use = "utf-8";
            }
            try { return Encoding.GetEncoding(use).GetString(bytes); }
            catch { return Encoding.UTF8.GetString(bytes); }
        }

        private static string HtmlDecode(string s)
        {
            if (s == null) return "";
            try { return WebUtility.HtmlDecode(s); } catch { return s; }
        }

        private static Dictionary<string, string> ParseAttrs(string tag)
        {
            Dictionary<string, string> attrs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Regex re = new Regex("([\\w:-]+)\\s*=\\s*(?:\"([^\"]*)\"|'([^']*)'|([^\\s>]+))", RegexOptions.IgnoreCase);
            MatchCollection mc = re.Matches(tag);
            for (int i = 0; i < mc.Count; i++)
            {
                Match m = mc[i];
                string val = m.Groups[2].Success ? m.Groups[2].Value : (m.Groups[3].Success ? m.Groups[3].Value : m.Groups[4].Value);
                string key = m.Groups[1].Value.ToLowerInvariant();
                if (!attrs.ContainsKey(key)) attrs[key] = HtmlDecode(val);
            }
            return attrs;
        }

        private static string AbsUrl(string u, string baseUrl)
        {
            if (string.IsNullOrEmpty(u)) return "";
            try
            {
                Uri b = new Uri(baseUrl);
                Uri r;
                if (Uri.TryCreate(b, u, out r)) return r.AbsoluteUri;
            }
            catch { }
            return u;
        }

        private static void ParseHtmlMeta(string html, string baseUrl, PageMeta meta)
        {
            if (string.IsNullOrEmpty(html)) return;
            Match tm = Regex.Match(html, "<title[^>]*>([\\s\\S]*?)</title>", RegexOptions.IgnoreCase);
            if (tm.Success)
            {
                meta.Title = Regex.Replace(HtmlDecode(tm.Groups[1].Value), "\\s+", " ").Trim();
            }
            Dictionary<string, string> metas = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            MatchCollection metaTags = Regex.Matches(html, "<meta\\b[^>]*>", RegexOptions.IgnoreCase);
            for (int i = 0; i < metaTags.Count; i++)
            {
                Dictionary<string, string> a = ParseAttrs(metaTags[i].Value);
                string key = "";
                if (a.ContainsKey("property")) key = a["property"].ToLowerInvariant();
                else if (a.ContainsKey("name")) key = a["name"].ToLowerInvariant();
                else if (a.ContainsKey("itemprop")) key = a["itemprop"].ToLowerInvariant();
                string content;
                if (key.Length > 0 && a.TryGetValue("content", out content) && !metas.ContainsKey(key))
                {
                    metas[key] = content;
                }
            }
            string val;
            if (metas.TryGetValue("og:description", out val) && val.Length > 0) meta.Description = val;
            else if (metas.TryGetValue("twitter:description", out val) && val.Length > 0) meta.Description = val;
            else if (metas.TryGetValue("description", out val)) meta.Description = val;

            if (metas.TryGetValue("keywords", out val)) meta.Keywords = val;
            string image = "";
            if (metas.TryGetValue("og:image", out val) && val.Length > 0) image = val;
            else if (metas.TryGetValue("twitter:image", out val) && val.Length > 0) image = val;
            else if (metas.TryGetValue("twitter:image:src", out val)) image = val;
            meta.ImageUrl = AbsUrl(image, baseUrl);
            if (metas.TryGetValue("og:type", out val)) meta.OgType = val;

            MatchCollection linkTags = Regex.Matches(html, "<link\\b[^>]*>", RegexOptions.IgnoreCase);
            for (int i = 0; i < linkTags.Count; i++)
            {
                Dictionary<string, string> a = ParseAttrs(linkTags[i].Value);
                string rel, href;
                if (a.TryGetValue("rel", out rel) && a.TryGetValue("href", out href) &&
                    Regex.IsMatch(rel, "\\bicon\\b", RegexOptions.IgnoreCase))
                {
                    meta.FaviconUrl = AbsUrl(href, baseUrl);
                    break;
                }
            }
        }

        private static string HtmlEscape(string s)
        {
            if (s == null) return "";
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#39;");
        }

        // 严格复刻 Edge 实测的 CF_HTML 模板（头部 105 字节，UTF-8，末尾 NUL）
        public static byte[] BuildCfHtml(string url, string title)
        {
            string anchor = "<a href=\"" + HtmlEscape(url) + "\">" + HtmlEscape(title) + "</a>";
            string prefix = "<html>\r\n<body>\r\n<!--StartFragment-->";
            string suffix = "<!--EndFragment-->\r\n</body>\r\n</html>";
            byte[] prefixBytes = Encoding.UTF8.GetBytes(prefix);
            byte[] anchorBytes = Encoding.UTF8.GetBytes(anchor);
            byte[] suffixBytes = Encoding.UTF8.GetBytes(suffix);
            int startHtml = 105;
            int startFragment = startHtml + prefixBytes.Length;
            int endFragment = startFragment + anchorBytes.Length;
            int endHtml = endFragment + suffixBytes.Length;
            string header =
                "Version:0.9\r\n" +
                "StartHTML:" + startHtml.ToString("D10") + "\r\n" +
                "EndHTML:" + endHtml.ToString("D10") + "\r\n" +
                "StartFragment:" + startFragment.ToString("D10") + "\r\n" +
                "EndFragment:" + endFragment.ToString("D10") + "\r\n";
            byte[] headerBytes = Encoding.ASCII.GetBytes(header);
            MemoryStream ms = new MemoryStream();
            ms.Write(headerBytes, 0, headerBytes.Length);
            ms.Write(prefixBytes, 0, prefixBytes.Length);
            ms.Write(anchorBytes, 0, anchorBytes.Length);
            ms.Write(suffixBytes, 0, suffixBytes.Length);
            ms.WriteByte(0);
            return ms.ToArray();
        }

        private static void AppendJsonField(StringBuilder sb, string key, string value, ref bool first)
        {
            if (!first) sb.Append(',');
            first = false;
            sb.Append('"').Append(key).Append("\":\"").Append(BridgeServer.JsonEscape(value ?? "")).Append('"');
        }

        private static bool IsLoopbackHost(string host)
        {
            if (string.IsNullOrEmpty(host)) return true;
            string h = host.ToLowerInvariant();
            return h == "localhost" || h == "127.0.0.1" || h == "::1" || h == "[::1]" || h.StartsWith("127.");
        }

        public static string BuildLinkPreviewJson(string url, Uri uri, PageMeta meta, string title, string mode)
        {
            string preferred = mode == "plain" ? "text/plain;content=plain-url" : "text/html;content=titled-hyperlink";
            StringBuilder sb = new StringBuilder();
            sb.Append('{');
            bool first = true;
            if (uri.IsFile)
            {
                AppendJsonField(sb, "preferred_format", preferred, ref first);
                AppendJsonField(sb, "title", title, ref first);
                AppendJsonField(sb, "type", "website", ref first);
                AppendJsonField(sb, "url", url, ref first);
            }
            else
            {
                AppendJsonField(sb, "description", meta.Description, ref first);
                AppendJsonField(sb, "domain", IsLoopbackHost(uri.Host) ? "" : uri.Host, ref first);
                if (!string.IsNullOrEmpty(meta.FaviconUrl)) AppendJsonField(sb, "favicon_url", meta.FaviconUrl, ref first);
                AppendJsonField(sb, "image_url", meta.ImageUrl, ref first);
                AppendJsonField(sb, "keywords", meta.Keywords, ref first);
                AppendJsonField(sb, "og_type", string.IsNullOrEmpty(meta.OgType) ? "website" : meta.OgType, ref first);
                AppendJsonField(sb, "preferred_format", preferred, ref first);
                AppendJsonField(sb, "title", title, ref first);
                AppendJsonField(sb, "type", "website", ref first);
                AppendJsonField(sb, "url", url, ref first);
            }
            sb.Append('}');
            return sb.ToString();
        }
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool createdNew;
            using (Mutex mutex = new Mutex(true, "Local\\EdgeUrlFormatHelper_SingleInstance", out createdNew))
            {
                if (!createdNew) return;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new HelperApp());
            }
        }
    }
}