using System.Net;
using System.Text.Json;
using System.Threading.Channels;
using CfipServer;
using Microsoft.Extensions.FileProviders;

// ===== 命令行模式（无需 HTTP 服务）=====
if (args.Length > 0)
{
    var log = new Logger();
    if (args.Length >= 1 && args[0] == "selftest")
    {
        // 解析与生成格式自检（不联网）
        var text = """
            # 2 best cf ips scanned at 2026-01-01 00:00
            104.17.156.65:443#US-112409-0001 🇺🇸 SJC 1.2M
            172.64.149.89:443#SG 🇸🇬
            """;
        var cands = Pipeline.Parse(text);
        if (cands.Count != 2 || cands[0].Ip != "104.17.156.65" || cands[1].Country != "SG")
        { Console.Error.WriteLine("selftest failed: parse"); return 1; }
        if (Pipeline.SpeedText(1250) != "1.2M" || Pipeline.SpeedText(850) != "850K")
        { Console.Error.WriteLine("selftest failed: speed"); return 1; }
        if (!SelfUpdate.BuildUrl("https://x/y", "https://m/").Equals("https://m/https://x/y")) { Console.Error.WriteLine("selftest failed: build_url"); return 1; }
        if (SelfUpdate.CompareVersions("1.0.2", "1.0.1") <= 0 || SelfUpdate.CompareVersions("1.0.0", "1.0.0") != 0) { Console.Error.WriteLine("selftest failed: versions"); return 1; }
        Console.WriteLine("selftest ok");
        return 0;
    }
    if (args[0] == "--once" || args[0] == "--dry-run")
    {
        var cfg = Store.Load<ConfigData>(AppInfo.ConfigPath);
        var r = await Pipeline.Run(cfg, log, args[0] == "--once", null, null);
        Console.WriteLine(r.Success ? $"ok published={r.PublishState} best={r.BestAddr} rows={r.Top.Count}" : "failed: " + r.Error);
        return r.Success ? 0 : 1;
    }
    Console.Error.WriteLine("unknown argument: " + string.Join(' ', args));
    return 2;
}

// ===== 服务模式 =====
var builder = WebApplication.CreateBuilder(args);
var listenSocket = Environment.GetEnvironmentVariable("CFIP_SOCKET") ?? "";
if (listenSocket.Length > 0)
{
    try { if (File.Exists(listenSocket)) File.Delete(listenSocket); } catch { }
    builder.WebHost.ConfigureKestrel(k => k.ListenUnixSocket(listenSocket));
}
else
{
    var bind = Environment.GetEnvironmentVariable("CFIP_BIND") ?? "http://127.0.0.1:7989";
    builder.WebHost.UseUrls(bind);
}
var app = builder.Build();

Directory.CreateDirectory(AppInfo.DataDir);
Directory.CreateDirectory(AppInfo.LogsDir);
var logSvc = new Logger();

var service = new CfipService(logSvc);
var uiDir = AppInfo.UiDir;
var prefix = Environment.GetEnvironmentVariable("CFIP_GATEWAY_PREFIX") ?? "";
if (prefix == "/") prefix = "";
var webRoot = prefix.Trim('/').Length > 0 ? "/" + prefix.Trim('/') : "";

async Task HandleRpc(HttpContext ctx)
{
    JsonDocument doc;
    try { doc = await JsonDocument.ParseAsync(ctx.Request.Body); }
    catch { ctx.Response.StatusCode = 400; await ctx.Response.WriteAsync("bad json"); return; }
    var root = doc.RootElement;
    var id = root.TryGetProperty("id", out var idEl) ? idEl : default;
    var method = root.TryGetProperty("method", out var mEl) ? mEl.GetString() ?? "" : "";
    var @params = root.TryGetProperty("params", out var pEl) ? pEl : default;
    if (IsWriteMethod(method) && !IsAdmin(ctx.Request) && !IsLoopback(ctx.Connection))
    {
        ctx.Response.StatusCode = 403;
        await ctx.Response.WriteAsync("forbidden");
        return;
    }
    object? result = null;
    string? error = null;
    try { result = await service.Rpc(method, @params); }
    catch (Exception ex) { error = ex.Message; }
    ctx.Response.ContentType = "application/json; charset=utf-8";
    var resp = new Dictionary<string, object?> { ["type"] = "rpc", ["id"] = id.ValueKind == JsonValueKind.Undefined ? null : id, ["ok"] = error == null, ["result"] = result, ["error"] = error };
    await ctx.Response.WriteAsync(Store.Serialize(resp));
}

async Task HandleEvents(HttpContext ctx)
{
    ctx.Response.ContentType = "text/event-stream; charset=utf-8";
    ctx.Response.Headers.CacheControl = "no-cache";
    ctx.Response.Headers.Connection = "keep-alive";
    using var linked = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
    var ct = linked.Token;
    try
    {
        await ctx.Response.WriteAsync(": connected\n\n", ct);
        await ctx.Response.Body.FlushAsync(ct);
        await foreach (var ev in service.Events.ReadAllAsync(ct))
        {
            await ctx.Response.WriteAsync("data: " + Store.Serialize(ev) + "\n\n", ct);
            await ctx.Response.Body.FlushAsync(ct);
        }
    }
    catch (OperationCanceledException) { }
    catch (IOException) { }
}

async Task SendIndex(HttpContext ctx)
{
    var index = Path.Combine(uiDir, "index.html");
    if (!File.Exists(index)) { ctx.Response.StatusCode = 404; await ctx.Response.WriteAsync("ui not found: " + index); return; }
    ctx.Response.ContentType = "text/html; charset=utf-8";
    await ctx.Response.SendFileAsync(index);
}

IFileProvider uiFiles = Directory.Exists(uiDir) ? new PhysicalFileProvider(uiDir) : new NullFileProvider();
app.UseStaticFiles(new StaticFileOptions { FileProvider = uiFiles, RequestPath = webRoot });

app.MapGet("/api/health", () => Results.Json(new { ok = true, service = "cfip-server", version = AppInfo.Version }));
app.MapPost("/api/rpc", HandleRpc);
app.MapGet("/api/events", HandleEvents);
if (webRoot.Length > 0)
{
    app.MapGet(webRoot + "/", SendIndex);
    app.MapGet(webRoot + "/api/health", () => Results.Json(new { ok = true, service = "cfip-server", version = AppInfo.Version }));
    app.MapPost(webRoot + "/api/rpc", HandleRpc);
    app.MapGet(webRoot + "/api/events", HandleEvents);
}
app.MapGet("/api/health/{**rest}", (HttpContext ctx) => { ctx.Response.StatusCode = 404; return Task.CompletedTask; });
app.MapFallback(SendIndex);

// 健康检查端口文件（供飞牛 cmd/main 探测）：直接由 TcpListener 应答，避免同端口起第二个 Kestrel
var healthBind = Environment.GetEnvironmentVariable("CFIP_HEALTH_BIND");
var healthPortFile = Environment.GetEnvironmentVariable("CFIP_HEALTH_PORT_FILE");
if (!string.IsNullOrWhiteSpace(healthBind))
{
    var listener = new System.Net.Sockets.TcpListener(IPEndPoint.Parse(healthBind));
    listener.Start();
    var port = ((IPEndPoint)listener.LocalEndpoint).Port;
    if (!string.IsNullOrWhiteSpace(healthPortFile)) File.WriteAllText(healthPortFile, port.ToString());
    app.Lifetime.ApplicationStopping.Register(() => listener.Stop());
    _ = Task.Run(async () =>
    {
        var body = $"{{\"ok\":true,\"service\":\"cfip-server\",\"version\":\"{AppInfo.Version}\"}}";
        var bodyBytes = System.Text.Encoding.UTF8.GetBytes(body);
        var resp = System.Text.Encoding.UTF8.GetBytes(
            $"HTTP/1.1 200 OK\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {bodyBytes.Length}\r\nConnection: close\r\n\r\n").Concat(bodyBytes).ToArray();
        while (true)
        {
            System.Net.Sockets.TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(); }
            catch { break; }
            _ = Task.Run(async () =>
            {
                using (client)
                {
                    try { using var s = client.GetStream(); await s.WriteAsync(resp); await s.FlushAsync(); }
                    catch { }
                }
            });
        }
    });
}

service.Log.Write($"服务启动 {AppInfo.Version}  {(listenSocket.Length > 0 ? "unix:" + listenSocket : app.Urls.FirstOrDefault())}  data={AppInfo.DataDir} ui={uiDir} prefix={prefix}");
if (Environment.GetEnvironmentVariable("CFIP_RUN_ON_START") == "1")
    _ = service.TriggerRun("启动触发");
app.Lifetime.ApplicationStopping.Register(() => service.Shutdown());
await app.RunAsync();
return 0;

static bool IsAdmin(HttpRequest req) => req.Headers.TryGetValue("x-trim-isadmin", out var v) && v.ToString().Equals("true", StringComparison.OrdinalIgnoreCase);
static bool IsLoopback(ConnectionInfo c) => IPAddress.TryParse(c.RemoteIpAddress?.ToString() ?? "", out var ip) && IPAddress.IsLoopback(ip);
static bool IsWriteMethod(string method) => !(method is "app.info" or "state.get" or "config.get" or "logs.read" or "app.update.check" or "app.update.log" or "app.update.downloadProgress");

// ===== 服务 =====
public sealed partial class CfipService
{
    private readonly Logger _log;
    public Logger Log => _log;
    private readonly Channel<object> _events = Channel.CreateUnbounded<object>();
    private readonly object _runLock = new();
    private readonly RunProgress _progress = new();
    private DateTime _nextRunAt = DateTime.Now;
    private CancellationTokenSource? _runCts;
    private Task? _loopTask;
    private string _lastTrigger = "";

    public ChannelReader<object> Events => _events.Reader;

    public CfipService(Logger log)
    {
        _log = log;
        // 转发日志到 SSE
        _ = Task.Factory.StartNew(async () =>
        {
            await foreach (var line in log.Reader.ReadAllAsync())
                _events.Writer.TryWrite(new { name = "log", data = line });
        }, TaskCreationOptions.LongRunning);
        _loopTask = Task.Run(ScheduleLoop);
    }

    public void Shutdown() => _runCts?.Cancel();

    private void Emit(string name, object data) => _events.Writer.TryWrite(new { name, data });

    private async Task ScheduleLoop()
    {
        var cfg = Store.Load<ConfigData>(AppInfo.ConfigPath);
        _nextRunAt = DateTime.Now.AddMinutes(Math.Max(1, cfg.IntervalMinutes));
        if (cfg.RunOnStart) { _nextRunAt = DateTime.Now; }
        while (true)
        {
            var wait = _nextRunAt - DateTime.Now;
            if (wait > TimeSpan.Zero) await Task.Delay(wait);
            var c = Store.Load<ConfigData>(AppInfo.ConfigPath);
            if (!_progress.Running)
            {
                _ = TriggerRunAsync("定时");
            }
            _nextRunAt = DateTime.Now.AddMinutes(Math.Max(1, c.IntervalMinutes));
            Emit("schedule", new { nextRunAt = _nextRunAt.ToString("yyyy-MM-dd HH:mm:ss"), running = _progress.Running });
        }
    }

    public async Task TriggerRun(string trigger)
    {
        lock (_runLock)
        {
            if (_progress.Running) return;
            _progress.Running = true;
            _progress.Phase = "prepare";
            _progress.Round = 0;
            _progress.Done = 0;
            _progress.Total = 0;
            _progress.StartedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            _lastTrigger = trigger;
        }
        Emit("progress", Snapshot());
        try
        {
            var cfg = Store.Load<ConfigData>(AppInfo.ConfigPath);
            _log.Write("触发检测：" + trigger);
            _runCts = new CancellationTokenSource();
            var result = await Pipeline.Run(cfg, _log, true,
                pr => { /* 单个完成不单独推，进度按批次 */ },
                (done, total, round) =>
                {
                    _progress.Phase = "probe";
                    _progress.Round = round;
                    _progress.Done = done;
                    _progress.Total = total;
                    Emit("progress", Snapshot());
                });
            SaveState(result);
            _progress.Running = false;
            _progress.Phase = "idle";
            _progress.Message = result.Success ? "本轮完成" : result.Error;
            Emit("progress", Snapshot());
            Emit("state", StateSnapshot());
            _nextRunAt = DateTime.Now.AddMinutes(Math.Max(1, cfg.IntervalMinutes));
            Emit("schedule", new { nextRunAt = _nextRunAt.ToString("yyyy-MM-dd HH:mm:ss"), running = false });
        }
        catch (Exception ex)
        {
            _progress.Running = false;
            _progress.Phase = "idle";
            _progress.Message = ex.Message;
            _log.Write("[error] " + ex.Message, "E");
            Emit("progress", Snapshot());
        }
    }

    private async Task TriggerRunAsync(string trigger) => await Task.Run(() => TriggerRun(trigger));

    private void SaveState(RunResult r)
    {
        var rows = r.Top.Select((x, i) => new IpRow
        {
            Addr = x.Cand.Addr, Ip = x.Cand.Ip, Port = x.Cand.Port, Country = x.Cand.Country, Colo = x.Colo,
            ConnectMs = Math.Round(x.ConnectMs), TlsMs = Math.Round(x.TlsMs), TtfbMs = Math.Round(x.TtfbMs),
            SpeedKbps = Math.Round(x.SpeedKbps), Rank = i + 1
        }).ToList();
        var st = new StateData
        {
            LastRunAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            LastDurationSec = Math.Round(r.DurationSec, 1),
            LastSuccess = r.Success, LastError = r.Error,
            Candidates = r.Candidates, Round1Pass = r.Round1Pass, Round2Pass = r.Round2Pass,
            Published = r.Published, PublishState = r.PublishState,
            BestIp = r.BestIp, BestColo = r.BestColo, BestAddr = r.BestAddr, BestScore = r.BestScore,
            Text = r.Text, Rows = rows
        };
        Store.Save(AppInfo.StatePath, st);
    }

    private object Snapshot() => new
    {
        running = _progress.Running, phase = _progress.Phase, round = _progress.Round,
        done = _progress.Done, total = _progress.Total, message = _progress.Message,
        startedAt = _progress.StartedAt
    };

    private object StateSnapshot()
    {
        var st = Store.Load<StateData>(AppInfo.StatePath);
        return new
        {
            state = st,
            progress = Snapshot(),
            nextRunAt = _nextRunAt.ToString("yyyy-MM-dd HH:mm:ss"),
            appUpdate = _lastUpdate
        };
    }

    private UpdateResult? _lastUpdate;
    private UpdateProgress? _downloadProgress;
    public object? DownloadProgress() => _downloadProgress;

    public async Task<object?> Rpc(string method, JsonElement p)
    {
        var cfg = Store.Load<ConfigData>(AppInfo.ConfigPath);
        switch (method)
        {
            case "app.info":
                return new
                {
                    version = AppInfo.Version,
                    dataDir = AppInfo.DataDir,
                    uiDir = AppInfo.UiDir,
                    platform = "fnOS",
                    repo = SelfUpdate.AppRepo,
                    tokenConfigured = TokenStore.Get().Length > 0,
                    updateScript = FindUpdateScript(),
                    isAdmin = true,
                    gitHubConfigured = !string.IsNullOrWhiteSpace(cfg.RepoOwner)
                };
            case "state.get":
                return StateSnapshot();
            case "config.get":
                return new
                {
                    config = cfg,
                    tokenConfigured = TokenStore.Get().Length > 0,
                    intervalMinutes = cfg.IntervalMinutes
                };
            case "config.set":
                if (p.ValueKind == JsonValueKind.Object && p.TryGetProperty("config", out var cfgEl))
                {
                    var incoming = JsonSerializer.Deserialize<ConfigData>(cfgEl.GetRawText(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? cfg;
                    incoming.IntervalMinutes = Math.Clamp(incoming.IntervalMinutes, 1, 1440);
                    Store.Save(AppInfo.ConfigPath, incoming);
                    _nextRunAt = DateTime.Now.AddMinutes(incoming.IntervalMinutes);
                    Emit("schedule", new { nextRunAt = _nextRunAt.ToString("yyyy-MM-dd HH:mm:ss"), running = _progress.Running });
                    return new { saved = true };
                }
                throw new Exception("缺少 config");
            case "token.set":
                TokenStore.Set(Str(p, "token"));
                return new { ok = true };
            case "token.clear":
                TokenStore.Set("");
                return new { ok = true };
            case "runNow":
                if (_progress.Running) throw new Exception("已有检测在进行中");
                _ = TriggerRunAsync("手动");
                return new { ok = true, started = true };
            case "logs.read":
                return new { lines = _log.Recent(Math.Clamp(Int(p, "limit", 300), 1, 2000)) };
            case "app.update.check":
                var c = Store.Load<ConfigData>(AppInfo.ConfigPath);
                var result = await SelfUpdate.Check(c);
                _lastUpdate = result;
                return result;
            case "app.update.downloadProgress":
                return _downloadProgress;
            case "app.update.download":
                var dcfg = Store.Load<ConfigData>(AppInfo.ConfigPath);
                var asset = new UpdateAsset
                {
                    Name = Str(p, "name"),
                    Url = Str(p, "url"),
                    Size = Int64(p, "size"),
                    Sha256 = Str(p, "sha256")
                };
                if (string.IsNullOrWhiteSpace(asset.Url)) throw new Exception("缺少下载地址");
                if (string.IsNullOrWhiteSpace(asset.Name)) asset.Name = "CfipClient-nas-update.fpk";
                var version = Str(p, "version");
                var path = await SelfUpdate.Download(dcfg, asset, prog =>
                {
                    prog.Version = version;
                    _downloadProgress = prog;
                    Emit("app.updateProgress", prog);
                });
                return new { version, path };
            case "app.update.install":
                var fpk = Str(p, "path");
                if (string.IsNullOrWhiteSpace(fpk)) throw new Exception("缺少更新包路径");
                var logPath = SelfUpdate.Install(fpk);
                return new { ok = true, restarting = true, logPath };
            case "app.update.log":
                var lp = Path.Combine(AppInfo.LogsDir, "update.log");
                return new { path = lp, content = File.Exists(lp) ? File.ReadAllText(lp) : "" };
            default:
                throw new Exception("未知方法：" + method);
        }
    }

    private static string FindUpdateScript()
    {
        var env = Environment.GetEnvironmentVariable("CFIP_UPDATE_SCRIPT");
        if (!string.IsNullOrWhiteSpace(env)) return env;
        return Path.Combine(AppContext.BaseDirectory, "update_fpk.sh");
    }

    private static string Str(JsonElement p, string key) =>
        p.ValueKind == JsonValueKind.Object && p.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    private static int Int(JsonElement p, string key, int def) =>
        p.ValueKind == JsonValueKind.Object && p.TryGetProperty(key, out var v) && v.TryGetInt32(out var n) ? n : def;
    private static long Int64(JsonElement p, string key) =>
        p.ValueKind == JsonValueKind.Object && p.TryGetProperty(key, out var v) && v.TryGetInt64(out var n) ? n : 0;
}












