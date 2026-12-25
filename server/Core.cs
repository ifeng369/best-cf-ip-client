using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;

namespace CfipServer;

// ---------- 版本 / 路径 ----------
public static class AppInfo
{
    public static string Version => typeof(AppInfo).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(a => a.Key == "AppVersion")?.Value ?? "1.0.0";

    public static string DataDir =>
        Environment.GetEnvironmentVariable("CFIP_DATA_DIR") is { Length: > 0 } d ? d
        : Environment.GetEnvironmentVariable("TRIM_PKGVAR") is { Length: > 0 } v ? v
        : "/var/lib/cfip-client";

    public static string ConfigPath => Path.Combine(DataDir, "config.json");
    public static string StatePath => Path.Combine(DataDir, "state.json");
    public static string LogsDir => Path.Combine(DataDir, "logs");
    public static string TokenPath => Path.Combine(DataDir, "token.dat");

    public static string UiDir =>
        Environment.GetEnvironmentVariable("CFIP_UI_DIR") is { Length: > 0 } u ? u
        : Path.Combine(AppContext.BaseDirectory, "ui");
}

// ---------- 配置 ----------
public sealed class ConfigData
{
    public string[] SourceUrls { get; set; } =
    {
        "https://cdn.jsdelivr.net/gh/LancelotRar/best-cf-ips@main/best-cf-ip-scanned-top200.txt",
        "https://gh.ifeng369.top/https://raw.githubusercontent.com/LancelotRar/best-cf-ips/main/best-cf-ip-scanned-top200.txt"
    };
    public string ProbeHost { get; set; } = "speed.cloudflare.com";
    public string ProbePath { get; set; } = "/cdn-cgi/trace";
    public int Concurrency { get; set; } = 16;
    public int Round2Concurrency { get; set; } = 8;
    public int ConnectTimeoutMs { get; set; } = 800;
    public int HttpTimeoutMs { get; set; } = 4000;
    public int ProbeBudgetMs { get; set; } = 12000;
    public int MaxTtfbMs { get; set; } = 6000;
    public int MinPass { get; set; } = 15;
    public int ProbeSamples { get; set; } = 3;
    public bool AdaptiveConcurrency { get; set; } = true;
    public bool SpeedTestEnabled { get; set; } = true;
    public string SpeedTestPath { get; set; } = "/__down?bytes=1048576";
    public int SpeedCapBytes { get; set; } = 524288;
    public int SpeedBitsLimit { get; set; } = 4194304;
    public int SpeedTimeLimitMs { get; set; } = 6000;
    public int SpeedLimitAbort { get; set; } = 3;
    public int SpeedTop { get; set; } = 60;
    public int SpeedConcurrency { get; set; } = 4;
    public string RepoOwner { get; set; } = "";
    public string RepoName { get; set; } = "";
    public string RepoBranch { get; set; } = "main";
    public string CommitMessage { get; set; } = "chore: update best-cf-ip.txt [skip ci]";
    public int IntervalMinutes { get; set; } = 60;
    public bool RunOnStart { get; set; }
    public int LogKeepDays { get; set; } = 14;
    // 更新 / 下载加速（与 frpui 同语义）
    public string DownloadMode { get; set; } = "prefix";
    public string DownloadPrefix { get; set; } = "https://gh.ifeng369.top/";
    public string DownloadProxy { get; set; } = "";
    public bool AutoCheckAppUpdate { get; set; } = true;
}

// ---------- 状态 ----------
public sealed class IpRow
{
    public string Addr { get; set; } = "";
    public string Ip { get; set; } = "";
    public int Port { get; set; }
    public string Country { get; set; } = "";
    public string Colo { get; set; } = "";
    public double ConnectMs { get; set; }
    public double TlsMs { get; set; }
    public double TtfbMs { get; set; }
    public double SpeedKbps { get; set; }
    public int Rank { get; set; }
}

public sealed class StateData
{
    public string LastRunAt { get; set; } = "";
    public double LastDurationSec { get; set; }
    public bool LastSuccess { get; set; }
    public string LastError { get; set; } = "";
    public int Candidates { get; set; }
    public int Round1Pass { get; set; }
    public int Round2Pass { get; set; }
    public int Published { get; set; }
    public string PublishState { get; set; } = "";
    public string BestIp { get; set; } = "";
    public string BestColo { get; set; } = "";
    public string BestAddr { get; set; } = "";
    public double BestScore { get; set; }
    public string Text { get; set; } = "";
    public List<IpRow> Rows { get; set; } = new();
}

public sealed class RunProgress
{
    public bool Running { get; set; }
    public int Round { get; set; }
    public int Done { get; set; }
    public int Total { get; set; }
    public string Phase { get; set; } = "idle";
    public string Message { get; set; } = "";
    public string StartedAt { get; set; } = "";
}

public sealed class LogLine
{
    public string Time { get; set; } = "";
    public string Level { get; set; } = "I";
    public string Message { get; set; } = "";
}

// ---------- 日志 ----------
public sealed class Logger
{
    private static readonly Regex SecretRe = new("(github_pat_|ghp_|gho_|ghu_)[A-Za-z0-9_]+", RegexOptions.Compiled);
    private readonly ConcurrentQueue<LogLine> _recent = new();
    private readonly Channel<LogLine> _channel = Channel.CreateUnbounded<LogLine>();
    private readonly object _fileLock = new();

    public Logger()
    {
        Directory.CreateDirectory(AppInfo.DataDir);
        Directory.CreateDirectory(AppInfo.LogsDir);
        Prune();
        _ = Task.Run(PumpAsync);
    }

    public ChannelReader<LogLine> Reader => _channel.Reader;

    public static string Mask(string s) => string.IsNullOrEmpty(s) ? s : SecretRe.Replace(s, "$1****");

    public void Write(string msg, string level = "I")
    {
        var now = DateTime.Now;
        var line = new LogLine { Time = now.ToString("HH:mm:ss"), Level = level, Message = Mask(msg) };
        _recent.Enqueue(line);
        while (_recent.Count > 2000) _recent.TryDequeue(out _);
        _channel.Writer.TryWrite(line);
        lock (_fileLock)
        {
            try
            {
                File.AppendAllText(Path.Combine(AppInfo.LogsDir, $"cfip-{now:yyyyMMdd}.log"),
                    $"{now:yyyy-MM-dd} {line.Time} [{level}] {line.Message}\n");
            }
            catch { /* 日志写失败不影响主流程 */ }
        }
    }

    public LogLine[] Recent(int max) => _recent.ToArray().TakeLast(max).ToArray();

    private static void Prune()
    {
        try
        {
            var limit = DateTime.Now.AddDays(-14);
            foreach (var f in Directory.GetFiles(AppInfo.LogsDir, "cfip-*.log"))
                if (File.GetLastWriteTime(f) < limit) File.Delete(f);
        }
        catch { }
    }

    private async Task PumpAsync()
    {
        await foreach (var line in _channel.Reader.ReadAllAsync())
        {
            // 由 SSE 侧按订阅者消费，这里只消费保持通道有读者
            _ = line;
        }
    }
}

// ---------- 存储 ----------
public static class Store
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static T Load<T>(string path) where T : new()
    {
        try
        {
            if (File.Exists(path)) return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) ?? new T();
        }
        catch { }
        return new T();
    }

    public static void Save<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, Json));
        File.Move(tmp, path, true);
    }

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Json);
}

public static class TokenStore
{
    // 飞牛服务以 root 运行，数据目录权限 0600，仅本机 root 可读；不做任何跨平台分支
    public static string Get()
    {
        try
        {
            if (!File.Exists(AppInfo.TokenPath)) return "";
            return File.ReadAllText(AppInfo.TokenPath).Trim();
        }
        catch { return ""; }
    }

    public static void Set(string value)
    {
        Directory.CreateDirectory(AppInfo.DataDir);
        if (string.IsNullOrEmpty(value))
        {
            if (File.Exists(AppInfo.TokenPath)) File.Delete(AppInfo.TokenPath);
            return;
        }
        File.WriteAllText(AppInfo.TokenPath, value);
        try { File.SetUnixFileMode(AppInfo.TokenPath, UnixFileMode.UserRead | UnixFileMode.UserWrite); } catch { }
    }
}

// ---------- 检测管线（移植自 cfip-client.cs）----------
public sealed class ProbeResult
{
    public Candidate Cand = new();
    public bool Ok;
    public string Err = "";
    public double ConnectMs;
    public double TlsMs;
    public double TtfbMs;
    public int Round = 1;
    public double SpeedKbps;
    public string SpeedErr = "";
    public bool SpeedLimited;
    public string Colo = "";
    public double Score => TlsMs + TtfbMs;
}

public sealed class Candidate
{
    public string Addr = "";
    public string Ip = "";
    public int Port;
    public string Country = "";
    public string Rest = "";
}

public sealed class RunResult
{
    public bool Success;
    public string Error = "";
    public int Candidates;
    public int Round1Pass;
    public int Round2Pass;
    public int Published;
    public string PublishState = "";
    public string BestIp = "";
    public string BestColo = "";
    public string BestAddr = "";
    public double BestScore;
    public string Text = "";
    public List<ProbeResult> Top = new();
    public double DurationSec;
}

public sealed class SpeedOutcome
{
    public int Limited;
    public bool Aborted;
    public int Skipped;
}

public sealed class Pipeline
{
    private static readonly Regex EntryRe = new(
        @"^(?<addr>\S+?:\d+)#\s*(?<cc>[A-Za-z]{2,3})(?:-(?<batch>\d{6}))?(?:-(?<seq>\d+))?(?<rest>\s.*)?$",
        RegexOptions.Compiled);

    private static HttpClient NewHttp(TimeSpan? timeout = null) => new(new SocketsHttpHandler
    {
        UseProxy = false,
        AllowAutoRedirect = true,
        ConnectTimeout = TimeSpan.FromSeconds(10)
    })
    { Timeout = timeout ?? TimeSpan.FromSeconds(30) };

    public static List<Candidate> Parse(string text)
    {
        var list = new List<Candidate>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var m = EntryRe.Match(line);
            if (!m.Success) continue;
            var addr = m.Groups["addr"].Value;
            var i = addr.LastIndexOf(':');
            if (i <= 0 || !int.TryParse(addr[(i + 1)..], out var port)) continue;
            var ip = addr[..i];
            if (!seen.Add(ip + ":" + port)) continue;
            list.Add(new Candidate
            {
                Addr = addr, Ip = ip, Port = port,
                Country = m.Groups["cc"].Value.ToUpperInvariant(),
                Rest = m.Groups["rest"].Success ? m.Groups["rest"].Value : ""
            });
        }
        return list;
    }

    public static string SpeedText(double kbps) =>
        kbps >= 1024.0 ? (kbps / 1024.0).ToString("0.0") + "M" : kbps.ToString("0") + "K";

    public static string Compose(List<ProbeResult> list, DateTime now)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append("# ").Append(list.Count).Append(" best cf ips scanned at ").Append(now.ToString("yyyy-MM-dd HH:mm")).Append('\n');
        var batch = now.ToString("MMddHH");
        for (int i = 0; i < list.Count; i++)
        {
            var x = list[i];
            sb.Append(x.Cand.Addr).Append('#').Append(x.Cand.Country).Append('-').Append(batch)
              .Append('-').Append((i + 1).ToString("0000")).Append(x.Cand.Rest);
            if (x.Colo.Length > 0) sb.Append(' ').Append(x.Colo);
            if (x.SpeedKbps > 0) sb.Append(' ').Append(SpeedText(x.SpeedKbps));
            sb.Append('\n');
        }
        return sb.ToString();
    }

    public static string DataOnly(string? text)
    {
        if (text == null) return "";
        var lines = text.Replace("\r\n", "\n").Split('\n').Select(s => s.Trim()).Where(s => s.Length > 0 && !s.StartsWith('#'));
        return string.Join("\n", lines);
    }

    private static double Median(List<double> v)
    {
        if (v.Count == 0) return 0;
        v.Sort();
        int m = v.Count / 2;
        return v.Count % 2 == 1 ? v[m] : (v[m - 1] + v[m]) / 2.0;
    }

    private static double ColoKey(ProbeResult pr, string colo) => colo.Length > 0 && pr.Colo == colo ? pr.Score * 0.92 : pr.Score;

    private static string FailKind(string err)
    {
        if (string.IsNullOrEmpty(err)) return "其它";
        if (err.Contains("超出总预算")) return "预算超时";
        if (err.Contains("连接超时")) return "连接超时";
        if (err.Contains("读取数据") || err.Contains("没有正确答复")) return "读超时";
        if (err.Contains("无响应")) return "无响应";
        if (err.Contains("不含 colo")) return "无 colo";
        if (Regex.IsMatch(err, @"\b403\b")) return "403";
        if (Regex.IsMatch(err, @"\b429\b")) return "429 限速";
        if (Regex.IsMatch(err, @"\b5\d\d\b")) return "5xx";
        if (err.Contains("SSL", StringComparison.OrdinalIgnoreCase) || err.Contains("TLS", StringComparison.OrdinalIgnoreCase) ||
            err.Contains("Socket", StringComparison.OrdinalIgnoreCase) || err.Contains("身份验证")) return "TLS 失败";
        if (err.Contains("HTTP")) return "HTTP 其它";
        if (err.Contains("Socket", StringComparison.OrdinalIgnoreCase) || err.Contains("连接")) return "连接失败";
        return "其它";
    }

    private static void LogFailSummary(Logger log, string round, List<ProbeResult> all)
    {
        var bad = all.Where(x => !x.Ok).ToList();
        if (bad.Count == 0) return;
        var groups = bad.GroupBy(x => FailKind(x.Err)).OrderByDescending(g => g.Count()).ToList();
        log.Write($"[stat] {round}失败 {bad.Count}/{all.Count}：" + string.Join("、", groups.Select(g => g.Key + " " + g.Count())));
        foreach (var g in groups.Take(3))
        {
            var sample = g.Select(x => x.Err).FirstOrDefault(e => !string.IsNullOrEmpty(e)) ?? "";
            if (sample.Length > 100) sample = sample[..100];
            log.Write($"[stat]   {g.Key} 例: {sample}");
        }
    }

    private static async Task<string> FetchText(string url, Logger log)
    {
        using var http = NewHttp();
        Exception? last = null;
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                var resp = await http.GetAsync(url);
                if (!resp.IsSuccessStatusCode) throw new Exception("HTTP " + (int)resp.StatusCode);
                var text = await resp.Content.ReadAsStringAsync();
                if (string.IsNullOrWhiteSpace(text)) throw new Exception("内容为空");
                return text.TrimStart('\uFEFF');
            }
            catch (Exception ex) { last = ex; }
            if (attempt < 3) await Task.Delay(1000 * attempt);
        }
        throw new Exception(last?.Message ?? "未知错误");
    }

    private static async Task<ProbeResult> ProbeOne(ConfigData cfg, Candidate cand, int round)
    {
        var res = new ProbeResult { Cand = cand, Round = round };
        var task = Task.Run(() => ProbeSync(cfg, cand, res));
        var done = await Task.WhenAny(task, Task.Delay(Math.Max(1000, cfg.ProbeBudgetMs)));
        if (done != task) { res.Ok = false; res.Err = "超出总预算"; return res; }
        return res;
    }

    private static void ProbeSync(ConfigData cfg, Candidate cand, ProbeResult res)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            using var sock = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.InterNetwork, System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp);
            var connectTask = sock.ConnectAsync(cand.Ip, cand.Port);
            if (!connectTask.Wait(Math.Max(100, cfg.ConnectTimeoutMs))) throw new TimeoutException("TCP 连接超时");
            connectTask.GetAwaiter().GetResult();
            res.ConnectMs = sw.Elapsed.TotalMilliseconds;
            sw.Restart();
            using var ns = new System.Net.Sockets.NetworkStream(sock, false);
            using var ssl = new System.Net.Security.SslStream(ns, false);
            ssl.AuthenticateAsClient(cfg.ProbeHost);
            res.TlsMs = sw.Elapsed.TotalMilliseconds;

            var path = string.IsNullOrEmpty(cfg.ProbePath) ? "/cdn-cgi/trace" : cfg.ProbePath;
            if (!path.StartsWith('/')) path = "/" + path;
            var req = $"GET {path} HTTP/1.1\r\nHost: {cfg.ProbeHost}\r\nUser-Agent: cfip-client/2.0\r\nAccept: */*\r\nAccept-Encoding: identity\r\nConnection: close\r\n\r\n";
            sw.Restart();
            var rb = System.Text.Encoding.ASCII.GetBytes(req);
            ssl.Write(rb, 0, rb.Length);
            ssl.Flush();

            int io = Math.Max(1000, cfg.HttpTimeoutMs);
            sock.ReceiveTimeout = io;
            sock.SendTimeout = io;
            var buf = new byte[4096];
            using var ms = new MemoryStream();
            bool first = true;
            while (ms.Length < 65536)
            {
                int n;
                try { n = ssl.Read(buf, 0, buf.Length); }
                catch (IOException) { break; }
                if (n <= 0) break;
                if (first) { res.TtfbMs = sw.Elapsed.TotalMilliseconds; first = false; }
                ms.Write(buf, 0, n);
            }
            var body = System.Text.Encoding.ASCII.GetString(ms.ToArray());
            if (body.Length == 0) throw new Exception("无响应（0 字节）");
            if (!body.Contains(" 200 ") && !body.StartsWith("HTTP/1.1 200"))
            {
                var head = body.Length > 80 ? body[..80] : body;
                head = head.Replace("\r", " ").Replace("\n", " ").Trim();
                throw new Exception("HTTP " + head);
            }
            var cm = Regex.Match(body, "colo=([A-Za-z0-9]+)");
            if (!cm.Success) throw new Exception("响应内容不含 colo");
            res.Colo = cm.Groups[1].Value.ToUpperInvariant();
            res.Ok = true;
        }
        catch (Exception ex) { res.Ok = false; res.Err = ex.GetBaseException().Message; }
    }

    private static async Task<ProbeResult> ProbeSample(ConfigData cfg, Candidate cand, int round, int samples)
    {
        var oks = new List<ProbeResult>();
        string lastErr = "";
        for (int i = 0; i < samples; i++)
        {
            var one = await ProbeOne(cfg, cand, round);
            if (one.Ok) oks.Add(one); else lastErr = one.Err;
            if (i + 1 < samples) await Task.Delay(120);
        }
        if (oks.Count == 0) return new ProbeResult { Cand = cand, Round = round, Ok = false, Err = lastErr };
        int need = Math.Max(1, (samples + 1) / 2);
        var res = new ProbeResult { Cand = cand, Round = round, Ok = oks.Count >= need };
        res.ConnectMs = Median(oks.Select(x => x.ConnectMs).ToList());
        res.TlsMs = oks.Min(x => x.TlsMs);
        res.TtfbMs = Median(oks.Select(x => x.TtfbMs).ToList());
        res.Colo = oks.Select(x => x.Colo).FirstOrDefault(c => !string.IsNullOrEmpty(c)) ?? "";
        if (!res.Ok) res.Err = $"仅 {oks.Count}/{samples} 次成功";
        return res;
    }

    private static async Task<List<ProbeResult>> ProbeAll(ConfigData cfg, List<Candidate> cands, int round, int conc, Logger log, Action<ProbeResult>? onEach, Action<int, int>? onTick)
    {
        int maxConc = Math.Max(1, conc);
        int cur = maxConc;
        int samples = round >= 2 ? Math.Max(1, Math.Min(5, cfg.ProbeSamples)) : 1;
        var all = new List<ProbeResult>();
        int idx = 0;
        while (idx < cands.Count)
        {
            var batch = cands.Skip(idx).Take(cur).ToList();
            idx += batch.Count;
            var part = (await Task.WhenAll(batch.Select(c => ProbeSample(cfg, c, round, samples)))).ToList();
            if (onEach != null) foreach (var pr in part) { try { onEach(pr); } catch { } }
            all.AddRange(part);
            if (onTick != null) { try { onTick(all.Count, cands.Count); } catch { } }
            if (cfg.AdaptiveConcurrency && part.Count > 0)
            {
                double fail = part.Count(x => !x.Ok) / (double)part.Count;
                int next = cur;
                if (fail > 0.25 && cur > 8) next = Math.Max(8, cur / 2);
                else if (fail < 0.05 && cur < maxConc) next = Math.Min(maxConc, cur + 8);
                if (next != cur)
                {
                    log.Write($"[adapt] 失败率 {fail * 100:0}%，并发 {cur} -> {next}");
                    cur = next;
                }
            }
        }
        return all;
    }

    private static async Task SpeedAll(ConfigData cfg, List<ProbeResult> list, Logger log, Action<ProbeResult>? onEach, SpeedOutcome outcome)
    {
        int top = cfg.SpeedTop;
        int conc = Math.Max(1, cfg.SpeedConcurrency);
        int limitAbort = Math.Max(0, cfg.SpeedLimitAbort);
        var targets = (top <= 0 || top > list.Count) ? list : list.Take(top).ToList();
        int streak = 0;
        for (int i = 0; i < targets.Count; i += conc)
        {
            var batch = targets.Skip(i).Take(conc).ToList();
            var flags = await Task.WhenAll(batch.Select(pr => Task.Run(() =>
            {
                SpeedSync(cfg, pr);
                if (onEach != null) { try { onEach(pr); } catch { } }
                return pr.SpeedLimited;
            })));
            int lim = flags.Count(f => f);
            if (lim > 0) streak += lim; else streak = 0;
            outcome.Limited += lim;
            if (limitAbort > 0 && streak >= limitAbort)
            {
                int skipped = targets.Count - (i + batch.Count);
                for (int k = i + batch.Count; k < targets.Count; k++) targets[k].SpeedErr = "限速中止";
                outcome.Aborted = true;
                outcome.Skipped = skipped;
                log.Write($"[speed] 连续 {streak} 个 429，中止本轮测速（剩余 {skipped} 个未测；速度数据不可信，列表按延迟排序）");
                return;
            }
            if (i + conc < targets.Count) await Task.Delay(150);
        }
    }

    private static void SpeedSync(ConfigData cfg, ProbeResult pr)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var host = cfg.ProbeHost;
            var path = cfg.SpeedTestPath;
            if (string.IsNullOrEmpty(path)) path = "/__down?bytes=1048576";
            if (!path.StartsWith('/')) path = "/" + path;
            int cap = Math.Max(32768, cfg.SpeedCapBytes);
            using var sock = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.InterNetwork, System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp);
            var ct = sock.ConnectAsync(pr.Cand.Ip, pr.Cand.Port);
            if (!ct.Wait(Math.Max(100, cfg.ConnectTimeoutMs))) throw new TimeoutException("TCP 连接超时");
            ct.GetAwaiter().GetResult();
            int io = Math.Max(6000, cfg.HttpTimeoutMs * 2);
            sock.ReceiveTimeout = io;
            sock.SendTimeout = io;
            using var ns = new System.Net.Sockets.NetworkStream(sock, false);
            using var ssl = new System.Net.Security.SslStream(ns, false);
            ssl.AuthenticateAsClient(host);
            var req = $"GET {path} HTTP/1.1\r\nHost: {host}\r\nUser-Agent: cfip-client/2.0\r\nAccept: */*\r\nAccept-Encoding: identity\r\nRange: bytes=0-{cap - 1}\r\nConnection: close\r\n\r\n";
            var rb = System.Text.Encoding.ASCII.GetBytes(req);
            ssl.Write(rb, 0, rb.Length);
            ssl.Flush();

            var header = new MemoryStream();
            var one = new byte[1];
            int st = 0;
            while (header.Length < 8192)
            {
                int n = ssl.Read(one, 0, 1);
                if (n <= 0) break;
                header.WriteByte(one[0]);
                byte b = one[0];
                if (st == 0 && b == (byte)'\r') st = 1;
                else if (st == 1 && b == (byte)'\n') st = 2;
                else if (st == 2 && b == (byte)'\r') st = 3;
                else if (st == 3 && b == (byte)'\n') break;
                else st = 0;
            }
            var head = System.Text.Encoding.ASCII.GetString(header.ToArray());
            if (!head.Contains(" 200 ") && !head.Contains(" 206 "))
            {
                if (head.Contains(" 429 ")) { pr.SpeedLimited = true; throw new Exception("429 限速"); }
                var line = head.Replace("\r", " ").Replace("\n", " ").Trim();
                if (line.Length > 80) line = line[..80];
                throw new Exception("HTTP " + line);
            }
            sw.Restart();
            var buf = new byte[16384];
            long total = 0;
            double firstAt = 0, lastAt = 0;
            long bitsLimit = Math.Max(300000, cfg.SpeedBitsLimit);
            int timeLimit = Math.Max(1000, cfg.SpeedTimeLimitMs);
            while (total < cap)
            {
                int n;
                try { n = ssl.Read(buf, 0, (int)Math.Min(buf.Length, cap - total)); }
                catch (IOException) { break; }
                if (n <= 0) break;
                if (total == 0) firstAt = sw.Elapsed.TotalMilliseconds;
                total += n;
                lastAt = sw.Elapsed.TotalMilliseconds;
                if (total * 8 >= bitsLimit) break;
                if (lastAt - firstAt > timeLimit) break;
            }
            if (total < 4096) throw new Exception($"样本过小 {total}B");
            double ms = Math.Max(1, lastAt - firstAt);
            pr.SpeedKbps = total / 1024.0 / (ms / 1000.0);
            pr.SpeedErr = "";
        }
        catch (Exception ex)
        {
            pr.SpeedKbps = 0;
            pr.SpeedErr = ex.GetBaseException().Message;
        }
    }

    public static async Task<RunResult> Run(ConfigData cfg, Logger log, bool publish, Action<ProbeResult>? onEach, Action<int, int, int>? onProgress, CancellationToken ct = default)
    {
        var r = new RunResult();
        var totalSw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            log.Write("=== 开始一轮检测 ===");
            string? text = null, usedUrl = null;
            foreach (var url in cfg.SourceUrls.Select(s => s.Trim()).Where(s => s.Length > 0))
            {
                try { text = await FetchText(url, log); usedUrl = url; break; }
                catch (Exception ex) { log.Write("[warn] 源失败 " + url + " -> " + ex.Message, "W"); }
            }
            if (text == null) throw new Exception("所有源地址均抓取失败");
            log.Write("源: " + usedUrl);

            var cands = Parse(text);
            r.Candidates = cands.Count;
            if (cands.Count == 0) throw new Exception("上游没有解析出任何 IP");
            log.Write($"候选项 {cands.Count} 个，开始第一轮复测（并发 {cfg.Concurrency}）");

            var sw = System.Diagnostics.Stopwatch.StartNew();
            var r1 = await ProbeAll(cfg, cands, 1, cfg.Concurrency, log,
                onEach, onProgress == null ? null : (d, t) => onProgress(d, t, 1));
            r.Round1Pass = r1.Count(x => x.Ok);
            log.Write($"第一轮通过 {r.Round1Pass}/{cands.Count}（耗时 {sw.Elapsed.TotalSeconds:0.0} s）");
            LogFailSummary(log, "第一轮", r1);
            sw.Restart();

            // 机房抖动抑制：优先与当前最优 IP 同机房（最多容忍 8% 的分数劣势）
            var prev = Store.Load<StateData>(AppInfo.StatePath);
            string curIp = prev.LastSuccess ? prev.BestIp : "";
            string curColo = r1.Where(x => x.Colo.Length > 0 && x.Cand.Ip == curIp).Select(x => x.Colo).FirstOrDefault() ?? "";
            if (curColo.Length == 0) curColo = prev.BestColo;
            if (curColo.Length > 0) log.Write($"[stat] 当前最优 {(curIp.Length > 0 ? curIp : "-")} 在机房 {curColo}，同机房优先");

            var top1 = r1.Where(x => x.Ok && x.TtfbMs > 0 && x.TtfbMs <= cfg.MaxTtfbMs)
                         .OrderBy(x => ColoKey(x, curColo)).ToList();
            if (top1.Count == 0) throw new Exception("第一轮没有任何可用 IP");

            log.Write($"第二轮复测全部 {top1.Count} 个");
            var r2 = await ProbeAll(cfg, top1.Select(x => x.Cand).ToList(), 2, cfg.Round2Concurrency, log,
                onEach, onProgress == null ? null : (d, t) => onProgress(d, t, 2));

            var coloMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var x in top1) if (x.Colo.Length > 0) coloMap[x.Cand.Ip] = x.Colo;
            foreach (var x in r2) if (x.Colo.Length == 0 && coloMap.TryGetValue(x.Cand.Ip, out var c)) x.Colo = c;

            var good = r2.Where(x => x.Ok && x.TtfbMs > 0 && x.TtfbMs <= cfg.MaxTtfbMs)
                         .OrderBy(x => ColoKey(x, curColo)).ToList();
            r.Round2Pass = good.Count;
            LogFailSummary(log, "第二轮", r2);
            log.Write($"第二轮通过 {good.Count}（耗时 {sw.Elapsed.TotalSeconds:0.0} s）");
            sw.Restart();

            if (good.Count < cfg.MinPass) throw new Exception($"达标 IP 只有 {good.Count} 个（阈值 {cfg.MinPass}），本轮作废，不更新 GitHub");
            var chosen = good.ToList();

            if (cfg.SpeedTestEnabled && top1.Count > 0)
            {
                log.Write($"测速 {top1.Count} 个（并发 {cfg.SpeedConcurrency}，每个 {cfg.SpeedCapBytes / 1024} KB）…");
                var so = new SpeedOutcome();
                await SpeedAll(cfg, top1, log, onEach, so);
                var sp = top1.Where(x => x.SpeedKbps > 0).ToList();
                log.Write($"测速完成 {sp.Count}/{top1.Count} 个" + (sp.Count > 0 ? $"，最快 {SpeedText(sp.Max(x => x.SpeedKbps))}/s" : ""));
                log.Write($"[time] 测速用时 {sw.Elapsed.TotalSeconds:0.0} s");
                MergeSpeeds(chosen, top1);
                if (!so.Aborted && sp.Count > 0)
                {
                    var measured = chosen.Where(x => x.SpeedKbps > 0).ToList();
                    var rest = chosen.Where(x => x.SpeedKbps <= 0).ToList();
                    measured.Sort((a, b) => b.SpeedKbps.CompareTo(a.SpeedKbps));
                    rest.Sort((a, b) => a.Score.CompareTo(b.Score));
                    chosen = measured.Concat(rest).ToList();
                }
            }

            r.Top = chosen;
            log.Write($"列表显示 {chosen.Count} 条（总耗时 {totalSw.Elapsed.TotalSeconds:0.0} s）");
            r.BestIp = chosen[0].Cand.Ip;
            r.BestColo = chosen[0].Colo;
            r.BestAddr = chosen[0].Cand.Addr;
            r.BestScore = chosen[0].Score;
            r.Text = Compose(chosen, DateTime.Now);
            log.Write($"最优 {chosen[0].Cand.Addr}  TLS {chosen[0].TlsMs:0}ms  TTFB {chosen[0].TtfbMs:0}ms");

            if (publish)
            {
                r.PublishState = await GitHub.PublishFile(cfg, "best-cf-ip.txt", r.Text, log);
                r.Published = r.PublishState == "pushed" ? 1 : 0;
            }
            else
            {
                r.PublishState = "skipped";
                log.Write("本轮不发布（dry-run）");
            }
            r.Success = true;
            log.Write("=== 本轮完成 ===");
        }
        catch (Exception ex)
        {
            r.Success = false;
            r.Error = ex.Message;
            log.Write("[error] " + ex.Message, "E");
        }
        r.DurationSec = totalSw.Elapsed.TotalSeconds;
        return r;
    }

    private static void MergeSpeeds(List<ProbeResult> target, List<ProbeResult> source)
    {
        var map = new Dictionary<string, ProbeResult>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in source) map.TryAdd(s.Cand.Ip + ":" + s.Cand.Port, s);
        foreach (var t in target)
        {
            if (map.TryGetValue(t.Cand.Ip + ":" + t.Cand.Port, out var s))
            {
                t.SpeedKbps = s.SpeedKbps;
                t.SpeedErr = s.SpeedErr;
            }
        }
    }
}

// ---------- GitHub 上传 ----------
public static class GitHub
{
    public static async Task<string> PublishFile(ConfigData cfg, string path, string text, Logger log)
    {
        var token = TokenStore.Get();
        if (token.Length == 0) throw new Exception("没有配置 GitHub token，无法发布");
        var owner = cfg.RepoOwner.Trim();
        var repo = string.IsNullOrWhiteSpace(cfg.RepoName) ? "best-cf-ip" : cfg.RepoName.Trim();
        if (owner.Length == 0) throw new Exception("没有配置 GitHub 仓库 owner，无法发布");
        var branch = string.IsNullOrWhiteSpace(cfg.RepoBranch) ? "main" : cfg.RepoBranch.Trim();
        var url = $"https://api.github.com/repos/{owner}/{repo}/contents/{Uri.EscapeDataString(path)}";

        using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = true })
        {
            Timeout = TimeSpan.FromSeconds(30)
        };
        http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "cfip-client/2.0");
        http.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/vnd.github+json");
        http.DefaultRequestHeaders.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
        http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);

        var getUrl = url + "?ref=" + Uri.EscapeDataString(branch);
        var get = await http.GetAsync(getUrl);
        string? sha = null, remoteText = null;
        var getBody = await get.Content.ReadAsStringAsync();
        if (get.IsSuccessStatusCode)
        {
            using var doc = JsonDocument.Parse(getBody);
            if (doc.RootElement.TryGetProperty("sha", out var s)) sha = s.GetString();
            if (doc.RootElement.TryGetProperty("content", out var c))
            {
                try { remoteText = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(c.GetString()!.Replace("\n", "").Replace("\\n", ""))); }
                catch { }
            }
        }
        else if ((int)get.StatusCode != 404)
        {
            throw new Exception($"读取远端失败 HTTP {(int)get.StatusCode}: {Trim(getBody, 200)}");
        }

        if (remoteText != null && Pipeline.DataOnly(remoteText) == Pipeline.DataOnly(text))
        {
            log.Write("远端列表与本地一致，跳过提交");
            return "unchanged";
        }

        var content = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(text));
        var payload = new Dictionary<string, object?>
        {
            ["message"] = string.IsNullOrWhiteSpace(cfg.CommitMessage) ? "chore: update best-cf-ip.txt [skip ci]" : cfg.CommitMessage,
            ["content"] = content,
            ["branch"] = branch
        };
        if (sha != null) payload["sha"] = sha;
        var body = System.Text.Json.JsonSerializer.Serialize(payload);
        var put = await http.PutAsync(url, new StringContent(body, System.Text.Encoding.UTF8, "application/json"));
        var putBody = await put.Content.ReadAsStringAsync();
        if (!put.IsSuccessStatusCode) throw new Exception($"提交失败 HTTP {(int)put.StatusCode}: {Trim(putBody, 300)}");
        var lines = Pipeline.DataOnly(text).Split('\n').Length;
        log.Write($"已提交 {path}（{lines} 行）");
        return "pushed";
    }

    private static string Trim(string? s, int n) => s == null ? "" : (s.Length <= n ? s : s[..n]);
}

// ---------- 更新检查 / 下载（照 frpui self_update.rs）----------
public sealed class UpdateAsset
{
    public string Name { get; set; } = "";
    public string Url { get; set; } = "";
    public long Size { get; set; }
    public string Sha256 { get; set; } = "";
}

public sealed class UpdateRelease
{
    public string Version { get; set; } = "";
    public string Tag { get; set; } = "";
    public string Notes { get; set; } = "";
    public string PageUrl { get; set; } = "";
    public UpdateAsset? Asset { get; set; }
}

public sealed class UpdateResult
{
    public string CurrentVersion { get; set; } = "";
    public string? LatestVersion { get; set; }
    public bool HasUpdate { get; set; }
    public UpdateRelease? Release { get; set; }
}

public sealed class UpdateProgress
{
    public string Version { get; set; } = "";
    public string Phase { get; set; } = "";
    public long Received { get; set; }
    public long Total { get; set; }
    public int Percent { get; set; }
    public string? Error { get; set; }
}

public static class SelfUpdate
{
    public const string AppRepo = "ifeng369/best-cf-ip-client";
    private const string RepoSlug = "ifeng369/best-cf-ip-client";
    public const string LatestUrl = $"https://github.com/{RepoSlug}/releases/latest/download/latest.json";
    public const string DefaultProxy = "https://gh.ifeng369.top/";

    public static int CompareVersions(string a, string b)
    {
        static int[] Parts(string v) => v.Trim().TrimStart('v', 'V').Split('-')[0].Split('.').Select(x => int.TryParse(x, out var n) ? n : 0).ToArray();
        var pa = Parts(a); var pb = Parts(b);
        for (int i = 0; i < Math.Max(pa.Length, pb.Length); i++)
        {
            int x = i < pa.Length ? pa[i] : 0, y = i < pb.Length ? pb[i] : 0;
            if (x != y) return x.CompareTo(y);
        }
        return 0;
    }

    public static bool ProxyMode(ConfigData cfg) => string.Equals(cfg.DownloadMode, "proxy", StringComparison.OrdinalIgnoreCase);

    public static string BuildUrl(string url, string mirror)
    {
        mirror = mirror.Trim();
        if (mirror.Length == 0) return url;
        var baseUrl = mirror.EndsWith('/') ? mirror : mirror + "/";
        return url.StartsWith(baseUrl, StringComparison.OrdinalIgnoreCase) ? url : baseUrl + url;
    }

    public static List<string> Candidates(string url, string mirror, bool usePrefix)
    {
        var list = new List<string>();
        void Add(string u) { if (!string.IsNullOrEmpty(u) && !list.Contains(u)) list.Add(u); }
        if (usePrefix)
        {
            if (!string.IsNullOrWhiteSpace(mirror)) Add(BuildUrl(url, mirror));
            Add(BuildUrl(url, DefaultProxy));
        }
        Add(url);
        return list;
    }

    private static HttpClient NewClient(ConfigData cfg)
    {
        var handler = new SocketsHttpHandler { AllowAutoRedirect = true, ConnectTimeout = TimeSpan.FromSeconds(10) };
        if (ProxyMode(cfg))
        {
            var proxy = cfg.DownloadProxy.Trim();
            if (proxy.Length == 0) throw new Exception("请填写代理地址");
            handler.Proxy = new System.Net.WebProxy(proxy);
        }
        return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
    }

    private static string CacheBust(string url) => url + (url.Contains('?') ? "&" : "?") + "_=" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public static async Task<UpdateResult> Check(ConfigData cfg)
    {
        var current = AppInfo.Version;
        using var http = NewClient(cfg);
        var mirror = ProxyMode(cfg) ? "" : cfg.DownloadPrefix;
        var usePrefix = !ProxyMode(cfg);
        string body = "";
        var errors = new List<string>();
        foreach (var url in Candidates(LatestUrl, mirror, usePrefix))
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, CacheBust(url));
                req.Headers.TryAddWithoutValidation("User-Agent", "CfipClient/" + current);
                req.Headers.TryAddWithoutValidation("Cache-Control", "no-cache");
                var resp = await http.SendAsync(req);
                if (resp.StatusCode == System.Net.HttpStatusCode.NotFound) { errors.Add("仓库还没有发布版本"); continue; }
                if (!resp.IsSuccessStatusCode) { errors.Add("HTTP " + (int)resp.StatusCode); continue; }
                body = await resp.Content.ReadAsStringAsync();
                if (!string.IsNullOrWhiteSpace(body)) break;
                errors.Add("内容为空");
            }
            catch (Exception ex) { errors.Add(ex.Message); }
        }
        if (string.IsNullOrWhiteSpace(body))
            throw new Exception("无法获取 CfipClient 更新清单：" + (errors.LastOrDefault() ?? "网络不可用"));

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        string Str(params string[] keys)
        {
            foreach (var k in keys)
                if (root.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String) return v.GetString() ?? "";
            return "";
        }
        var release = new UpdateRelease
        {
            Version = Str("version", "tag_name", "tag").Trim().TrimStart('v', 'V'),
            Tag = Str("tag", "tag_name"),
            Notes = Str("notes", "body").Trim(),
            PageUrl = Str("pageUrl", "html_url")
        };
        if (release.Version.Length == 0) throw new Exception("更新清单缺少版本号");
        if (release.Tag.Length == 0) release.Tag = "v" + release.Version;
        if (!release.PageUrl.StartsWith("http")) release.PageUrl = $"https://github.com/{RepoSlug}/releases/tag/{release.Tag}";
        if (release.Notes.Length > 4000) release.Notes = release.Notes[..4000];
        // NAS 资产按约定命名组装，大小/校验和从清单读取
        var assetName = $"CfipClient-nas-{release.Version}-amd64.fpk";
        long assetSize = 0;
        string assetSha = "";
        if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in assetsEl.EnumerateArray())
            {
                if (!a.TryGetProperty("name", out var n) || n.GetString() != assetName) continue;
                if (a.TryGetProperty("size", out var s) && s.TryGetInt64(out var sz)) assetSize = sz;
                if (a.TryGetProperty("sha256", out var h) && h.ValueKind == JsonValueKind.String) assetSha = h.GetString() ?? "";
                break;
            }
        }
        release.Asset = new UpdateAsset
        {
            Name = assetName,
            Url = $"https://github.com/{RepoSlug}/releases/download/{release.Tag}/{assetName}",
            Size = assetSize,
            Sha256 = assetSha
        };
        var hasUpdate = CompareVersions(release.Version, current) > 0;
        return new UpdateResult { CurrentVersion = current, LatestVersion = release.Version, HasUpdate = hasUpdate, Release = release };
    }

    public static async Task<string> Download(ConfigData cfg, UpdateAsset asset, Action<UpdateProgress> report)
    {
        var dir = Path.Combine(Path.GetTempPath());
        var target = Path.Combine(dir, $"CfipClient_update_{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}.fpk");
        report(new UpdateProgress { Phase = "downloading", Total = asset.Size });
        var errors = new List<string>();
        using var http = NewClient(cfg);
        var mirror = ProxyMode(cfg) ? "" : cfg.DownloadPrefix;
        foreach (var url in Candidates(asset.Url, mirror, !ProxyMode(cfg)))
        {
            try
            {
                if (File.Exists(target)) File.Delete(target);
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.TryAddWithoutValidation("User-Agent", "CfipClient/" + AppInfo.Version);
                req.Headers.TryAddWithoutValidation("Accept", "application/octet-stream");
                var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
                if (!resp.IsSuccessStatusCode) throw new Exception("下载失败：HTTP " + (int)resp.StatusCode);
                var total = resp.Content.Headers.ContentLength ?? asset.Size;
                long received = 0;
                var last = DateTime.UtcNow;
                using var sha = SHA256.Create();
                await using (var fs = File.Create(target))
                await using (var stream = await resp.Content.ReadAsStreamAsync())
                {
                    var buffer = new byte[81920];
                    int n;
                    while ((n = await stream.ReadAsync(buffer)) > 0)
                    {
                        await fs.WriteAsync(buffer.AsMemory(0, n));
                        sha.TransformBlock(buffer, 0, n, null, 0);
                        received += n;
                        if ((DateTime.UtcNow - last).TotalMilliseconds > 200 || (total > 0 && received >= total))
                        {
                            last = DateTime.UtcNow;
                            report(new UpdateProgress
                            {
                                Phase = "downloading", Received = received, Total = total,
                                Percent = total > 0 ? (int)Math.Min(100, received * 100 / total) : 0
                            });
                        }
                    }
                    sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                }
                var digest = Convert.ToHexString(sha.Hash!).ToLowerInvariant();
                if (!string.IsNullOrWhiteSpace(asset.Sha256) && !digest.Equals(asset.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
                    throw new Exception("更新包校验失败，已换用备用地址");
                report(new UpdateProgress { Phase = "done", Received = received, Total = asset.Size > received ? asset.Size : received, Percent = 100 });
                return target;
            }
            catch (Exception ex)
            {
                errors.Add(ex.Message);
                try { if (File.Exists(target)) File.Delete(target); } catch { }
            }
        }
        var error = errors.LastOrDefault() ?? "下载更新包失败";
        report(new UpdateProgress { Phase = "error", Error = error });
        throw new Exception(error);
    }

    // 启动脱离进程的更新脚本（飞牛/ Linux：setsid）
    public static string Install(string fpkPath)
    {
        var full = Path.GetFullPath(fpkPath);
        if (!full.EndsWith(".fpk", StringComparison.OrdinalIgnoreCase)) throw new Exception("更新包必须是 .fpk 文件");
        if (!File.Exists(full)) throw new Exception("更新包不存在：" + full);
        Directory.CreateDirectory(AppInfo.LogsDir);
        var logPath = Path.Combine(AppInfo.LogsDir, "update.log");
        void Append(string text)
        {
            try { File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {text}\n"); } catch { }
        }
        var script = Environment.GetEnvironmentVariable("CFIP_UPDATE_SCRIPT");
        if (string.IsNullOrWhiteSpace(script))
        {
            var local = Path.Combine(AppContext.BaseDirectory, "update_fpk.sh");
            script = File.Exists(local) ? local : local;
        }
        if (!File.Exists(script)) throw new Exception("更新脚本不存在：" + script);
        var outLog = "/var/log/cfip-update.log";
        try { if (File.Exists(outLog)) File.WriteAllText(outLog, ""); } catch { }
        Append($"开始安装更新包：{full}");
        Append($"更新脚本：{script}");
        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = "setsid",
            UseShellExecute = false,
            RedirectStandardOutput = false,
            RedirectStandardError = false,
            RedirectStandardInput = false
        };
        psi.ArgumentList.Add("/bin/sh");
        psi.ArgumentList.Add(script);
        psi.ArgumentList.Add(full);
        try
        {
            using var p = System.Diagnostics.Process.Start(psi);
            Append("更新脚本已启动");
        }
        catch (Exception ex)
        {
            Append("启动更新脚本失败：" + ex.Message);
            throw new Exception("启动更新脚本失败：" + ex.Message);
        }
        return logPath;
    }
}



