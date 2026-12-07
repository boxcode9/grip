// Grip - status lines for the tray menu: [status] in grip.ini.
// Each line is "Display name = <check> <target> [| open <thing>]". Checks run on a background thread,
// all in parallel, each bounded by its own timeout, so nothing here ever blocks the UI.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

sealed class StatusChecks : IDisposable
{
    public const int PathMs = 2000, TcpMs = 800, HttpMs = 2000, IntervalMs = 30000;

    /// One menu line, as a snapshot: changing it changes nothing.
    public sealed class Line
    {
        public string Name { get; private set; }
        public bool? Ok { get; private set; }        // null = not checked yet
        public string Detail { get; private set; }   // "12 ms", "12 ms, HTTP 401", "refused", "config: ..."
        public string Open { get; private set; }     // null = clicking does nothing

        /// "\u2713" up, "\u2717" down, "\u2026" not checked yet.
        public string Mark { get { return Ok == null ? "\u2026" : Ok.Value ? "\u2713" : "\u2717"; } }

        internal Line(string name, bool? ok, string detail, string open)
        {
            Name = name; Ok = ok; Detail = detail ?? ""; Open = open;
        }
    }

    enum Kind { Bad, Path, Tcp, Http }

    sealed class Item
    {
        public string Name, Spec, Target, Host, Open;
        public int Port;
        public Kind What;
        public bool? Ok;
        public string Detail = "";
        public Task<Result> Pending;     // last probe; a hung path check stays here until it returns
        public DateTime PendingSince;
    }

    sealed class Result
    {
        public bool Ok;
        public string Detail;
        public Result(bool ok, string detail) { Ok = ok; Detail = detail; }
    }

    readonly object gate = new object();
    List<Item> items = new List<Item>();
    Thread worker;
    bool wakeUp, linesChanged, disposed;

    /// Raised on the worker thread after a round of checks. Marshal to the UI before touching it.
    public event Action Changed;

    // ------------------------------------------------------------------ config
    /// Read [status]. Safe to call again on an ini reload: unchanged lines keep their last result.
    public void Load(Ini ini)
    {
        var fresh = new List<Item>();
        if (ini != null)
            foreach (var kv in ini.Section("status"))
            {
                Item it = Parse(kv.Key, kv.Value);
                if (it.What == Kind.Bad) Log.Write("status", "bad line \"" + kv.Key + " = " + kv.Value + "\": " + it.Detail.Substring(8));
                fresh.Add(it);
            }
        lock (gate)
        {
            foreach (Item it in fresh)
                foreach (Item old in items)
                    if (it.What != Kind.Bad && old.Name == it.Name && old.Spec == it.Spec)
                    {
                        it.Ok = old.Ok; it.Detail = old.Detail;
                        it.Pending = old.Pending; it.PendingSince = old.PendingSince;
                        break;
                    }
            items = fresh;
            linesChanged = true;
            wakeUp = true;
            Monitor.PulseAll(gate);
        }
    }

    static Item Parse(string name, string value)
    {
        var it = new Item();
        it.Name = name.Trim();
        it.Spec = (value ?? "").Trim();
        string spec = it.Spec;

        int bar = spec.IndexOf('|');
        if (bar >= 0)
        {
            string tail = spec.Substring(bar + 1).Trim();
            spec = spec.Substring(0, bar).Trim();
            if (!tail.StartsWith("open ", StringComparison.OrdinalIgnoreCase) || tail.Substring(5).Trim().Length == 0)
                return Bad(it, "after | write open <url, folder or exe>");
            it.Open = tail.Substring(5).Trim();
        }

        int sp = spec.IndexOf(' ');
        string check = (sp > 0 ? spec.Substring(0, sp) : spec).ToLowerInvariant();
        string target = sp > 0 ? spec.Substring(sp + 1).Trim() : "";
        if (target.Length == 0) return Bad(it, "use path <folder> | tcp <host:port> | http <url>");
        it.Target = target;

        switch (check)
        {
            case "path":
                it.What = Kind.Path;
                if (target.Length >= 2 && target[0] == '"' && target[target.Length - 1] == '"')
                    it.Target = target.Substring(1, target.Length - 2);
                return it;
            case "tcp":
            {
                int colon = target.LastIndexOf(':');
                int port;
                if (colon <= 0 || !int.TryParse(target.Substring(colon + 1), out port) || port < 1 || port > 65535)
                    return Bad(it, "tcp wants host:port, got \"" + target + "\"");
                it.Host = target.Substring(0, colon).Trim('[', ']');
                it.Port = port;
                it.What = Kind.Tcp;
                return it;
            }
            case "http":
            {
                Uri u;
                if (!Uri.TryCreate(target, UriKind.Absolute, out u) || (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps))
                    return Bad(it, "http wants a full http:// or https:// URL, got \"" + target + "\"");
                it.What = Kind.Http;
                return it;
            }
        }
        return Bad(it, "unknown check \"" + check + "\" (use path, tcp or http)");
    }

    static Item Bad(Item it, string error)
    {
        it.What = Kind.Bad;
        it.Ok = false;
        it.Detail = "config: " + error;
        return it;
    }

    // ------------------------------------------------------------------ public state
    /// A copy of the current lines, in ini order.
    public List<Line> Lines
    {
        get
        {
            lock (gate)
            {
                var l = new List<Line>(items.Count);
                foreach (Item it in items) l.Add(new Line(it.Name, it.Ok, it.Detail, it.Open));
                return l;
            }
        }
    }

    /// Start the background checker (first round right away, then every 30 s).
    public void Start()
    {
        lock (gate)
        {
            if (worker != null || disposed) return;
            worker = new Thread(Run);
            worker.IsBackground = true;
            worker.Name = "status";
            worker.Start();
        }
    }

    /// Ask for a round now. Never blocks; starts the checker if it isn't running.
    public void CheckNow()
    {
        Start();
        lock (gate)
        {
            wakeUp = true;
            Monitor.PulseAll(gate);
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            Monitor.PulseAll(gate);
        }
    }

    // ------------------------------------------------------------------ worker
    void Run()
    {
        while (true)
        {
            lock (gate)
            {
                if (disposed) return;
                wakeUp = false;           // this round answers every CheckNow/Load made before it; later ones get another
            }
            try { RunRound(); }
            catch (Exception ex) { Log.Write("status", "round failed: " + ex.Message); }
            lock (gate)
            {
                if (disposed) return;
                if (!wakeUp) Monitor.Wait(gate, IntervalMs);
            }
        }
    }

    void RunRound()
    {
        Item[] list;
        lock (gate) list = items.ToArray();

        var sw = Stopwatch.StartNew();
        var started = new Task<Result>[list.Length];
        var results = new Result[list.Length];
        for (int i = 0; i < list.Length; i++)
        {
            Item it = list[i];
            if (it.What == Kind.Bad) continue;
            Task<Result> prev = it.Pending;
            if (prev != null && !prev.IsCompleted)
            {
                // Last check is still stuck (a dead network drive): don't pile another thread on top of it.
                int secs = (int)(DateTime.UtcNow - it.PendingSince).TotalSeconds;
                results[i] = new Result(false, "no answer for " + secs + " s");
                continue;
            }
            Item capture = it;
            started[i] = Task.Factory.StartNew(() => Probe(capture), TaskCreationOptions.LongRunning);
            it.Pending = started[i];
            it.PendingSince = DateTime.UtcNow;
        }
        for (int i = 0; i < list.Length; i++)
        {
            if (started[i] == null) continue;
            // tcp/http stop themselves at their timeout (the 100 ms collects that answer); path can't, so it gets cut off.
            int grace = list[i].What == Kind.Path ? 0 : 100;
            int left = TimeoutOf(list[i].What) + grace - (int)sw.ElapsedMilliseconds;
            bool done;
            try { done = started[i].Wait(Math.Max(0, left)); }
            catch (Exception ex) { results[i] = new Result(false, ex.GetBaseException().Message); continue; }
            results[i] = done && started[i].Result != null
                ? started[i].Result
                : new Result(false, "no answer in " + Secs(TimeoutOf(list[i].What)));
        }

        bool changed;
        var log = new List<string>();
        lock (gate)
        {
            changed = linesChanged;
            linesChanged = false;
            for (int i = 0; i < list.Length; i++)
            {
                Result r = results[i];
                if (r == null) continue;
                Item it = list[i];
                if (it.Ok != r.Ok) log.Add(it.Name + " - " + (r.Ok ? "up" : "down") + " (" + r.Detail + ")");
                if (it.Ok != r.Ok || it.Detail != r.Detail) changed = true;
                it.Ok = r.Ok;
                it.Detail = r.Detail;
            }
            if (disposed) return;
        }
        foreach (string s in log) Log.Write("status", s);
        if (!changed) return;
        Action h = Changed;
        if (h != null)
            try { h(); }
            catch (Exception ex) { Log.Write("status", "Changed handler threw: " + ex.Message); }
    }

    static int TimeoutOf(Kind k)
    {
        return k == Kind.Tcp ? TcpMs : k == Kind.Http ? HttpMs : PathMs;
    }

    static string Secs(int ms)
    {
        return ms < 1000 ? ms + " ms" : (ms / 1000.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " s";
    }

    // ------------------------------------------------------------------ probes (run on their own thread)
    static Result Probe(Item it)
    {
        try
        {
            switch (it.What)
            {
                case Kind.Path: return ProbePath(it.Target);
                case Kind.Tcp: return ProbeTcp(it.Host, it.Port);
                case Kind.Http: return ProbeHttp(it.Target);
            }
            return new Result(false, "nothing to check");
        }
        catch (Exception ex)
        {
            return new Result(false, ex.Message);
        }
    }

    static Result ProbePath(string target)
    {
        var sw = Stopwatch.StartNew();
        string p = Environment.ExpandEnvironmentVariables(target);
        if (p.Length == 2 && p[1] == ':') p += "\\";                    // "Z:" means the drive root, not its current dir
        bool ok = Directory.Exists(p) || File.Exists(p);                 // can hang on a dead share: the caller times it out
        return ok ? new Result(true, sw.ElapsedMilliseconds + " ms") : new Result(false, "not found");
    }

    static Result ProbeTcp(string host, int port)
    {
        var sw = Stopwatch.StartNew();
        var c = new TcpClient();
        try
        {
            IAsyncResult ar = c.BeginConnect(host, port, null, null);
            if (!ar.AsyncWaitHandle.WaitOne(TcpMs)) return new Result(false, "no answer in " + Secs(TcpMs));
            c.EndConnect(ar);
            return new Result(true, sw.ElapsedMilliseconds + " ms");
        }
        catch (SocketException ex) { return new Result(false, Describe(ex)); }
        finally { c.Close(); }                                             // also cancels a connect that timed out
    }

    static Result ProbeHttp(string url)
    {
        var sw = Stopwatch.StartNew();
        var req = (HttpWebRequest)WebRequest.Create(url);
        req.Method = "GET";
        req.Proxy = null;                 // no WPAD lookup: it alone can take seconds
        req.AllowAutoRedirect = false;    // a redirect is an answer too
        req.KeepAlive = false;
        req.UserAgent = "Grip status check";
        req.Timeout = HttpMs;
        req.ReadWriteTimeout = HttpMs;

        IAsyncResult ar;
        try { ar = req.BeginGetResponse(null, null); }
        catch (WebException ex) { return new Result(false, Describe(ex)); }
        if (!ar.AsyncWaitHandle.WaitOne(Math.Max(0, HttpMs - (int)sw.ElapsedMilliseconds)))
        {
            req.Abort();
            return new Result(false, "no answer in " + Secs(HttpMs));
        }
        HttpWebResponse resp = null;
        int code;
        try
        {
            resp = (HttpWebResponse)req.EndGetResponse(ar);
            code = (int)resp.StatusCode;
        }
        catch (WebException ex)
        {
            resp = ex.Response as HttpWebResponse;
            if (resp == null) return new Result(false, Describe(ex));
            code = (int)resp.StatusCode;                                   // 401, 404, 500: the server answered
        }
        finally
        {
            if (resp != null) resp.Close();
        }
        string ms = sw.ElapsedMilliseconds + " ms";
        return new Result(true, code >= 200 && code < 300 ? ms : ms + ", HTTP " + code);
    }

    static string Describe(SocketException ex)
    {
        switch (ex.SocketErrorCode)
        {
            case SocketError.ConnectionRefused: return "refused";
            case SocketError.TimedOut: return "timed out";
            case SocketError.HostNotFound: case SocketError.NoData: return "unknown host";
            case SocketError.HostUnreachable: case SocketError.NetworkUnreachable: case SocketError.NetworkDown: return "unreachable";
        }
        return ex.Message;
    }

    static string Describe(WebException ex)
    {
        var se = ex.InnerException as SocketException;
        if (se == null && ex.InnerException != null) se = ex.InnerException.InnerException as SocketException;
        if (se != null) return Describe(se);
        switch (ex.Status)
        {
            case WebExceptionStatus.NameResolutionFailure: return "unknown host";
            case WebExceptionStatus.Timeout: return "no answer in " + Secs(HttpMs);
            case WebExceptionStatus.ConnectionClosed:
            case WebExceptionStatus.ReceiveFailure: return "connection closed without an answer";
            case WebExceptionStatus.TrustFailure:
            case WebExceptionStatus.SecureChannelFailure: return "TLS failed";
        }
        return ex.Message;
    }

    // ------------------------------------------------------------------ clicking a line
    /// Run the line's open target off the UI thread (ShellExecute on a dead share can hang).
    /// open = a URL, a folder or an exe; a quoted path may be followed by arguments: "C:\x\app.exe" --flag
    public static void Launch(Line line)
    {
        if (line == null || string.IsNullOrEmpty(line.Open)) return;
        string open = line.Open;
        var t = new Thread(delegate()
        {
            try
            {
                string file = open, args = "";
                if (open.StartsWith("\""))
                {
                    int q = open.IndexOf('"', 1);
                    if (q > 0) { file = open.Substring(1, q - 1); args = open.Substring(q + 1).Trim(); }
                }
                var psi = new ProcessStartInfo(Environment.ExpandEnvironmentVariables(file), Environment.ExpandEnvironmentVariables(args));
                psi.UseShellExecute = true;
                if (psi.FileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && Path.IsPathRooted(psi.FileName))
                    psi.WorkingDirectory = Path.GetDirectoryName(psi.FileName);
                using (Process.Start(psi)) { }
            }
            catch (Exception ex)
            {
                Log.Write("status", "open \"" + open + "\" failed: " + ex.Message);
            }
        });
        t.SetApartmentState(ApartmentState.STA);   // ShellExecute wants STA
        t.IsBackground = true;
        t.Name = "status-open";
        t.Start();
    }

    // ------------------------------------------------------------------ default ini
    /// The [status] section for a fresh grip.ini (or appended to one that predates it).
    public const string DefaultIniText =
@"; Status lines in the tray menu: a tick when the service answers, a cross when it doesn't.
; Checked in the background every 30 s.  Display name = <check> <target>  [| open <thing>]
;   path <folder>      the folder exists (2 s limit, so a dead network drive can't hang it)
;   tcp <host:port>    a TCP connect works within 0.8 s
;   http <url>         any HTTP answer within 2 s counts as up, even 401 or 404
; | open <thing> = what clicking the line does: a URL, a folder or an exe (""C:\x\app.exe"" args).
; Use 127.0.0.1, not localhost: localhost tries IPv6 first and can eat the whole timeout.
; Empty = no Status submenu in the tray. Examples (remove the ; to use one):
;   NAS = path Z:\ | open Z:\
;   Web UI = http http://127.0.0.1:8080/ | open http://127.0.0.1:8080/
;   SSH box = tcp 192.168.1.10:22
[status]
";
}
