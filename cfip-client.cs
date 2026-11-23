// Cloudflare IP 优选客户端（.NET Framework 4.x / WinForms / 单文件 / 零第三方依赖）
// 每小时：拉上游列表 -> 复测有效性与延迟 -> 生成 best-cf-ip.txt -> 推送 GitHub -> 刷新 hosts
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CfipClient
{
    internal class Config
    {
        private readonly List<KeyValuePair<string, string>> _items = new List<KeyValuePair<string, string>>();
        public string Path { get; private set; }

        public static Config Load(string path)
        {
            var cfg = new Config();
            cfg.Path = path;
            if (File.Exists(path))
            {
                foreach (var raw in File.ReadAllLines(path, Encoding.UTF8))
                {
                    var line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                    if (line.StartsWith("[")) continue;
                    var i = line.IndexOf('=');
                    if (i <= 0) continue;
                    cfg._items.Add(new KeyValuePair<string, string>(line.Substring(0, i).Trim(), line.Substring(i + 1).Trim()));
                }
            }
            return cfg;
        }

        public void Save()
        {
            var sb = new StringBuilder();
            sb.AppendLine("# best-cf-ip client 配置（修改后重启程序生效）");
            foreach (var kv in _items) sb.AppendLine(kv.Key + " = " + kv.Value);
            File.WriteAllText(Path, sb.ToString(), new UTF8Encoding(false));
        }

        public string Str(string key, string def)
        {
            for (int i = 0; i < _items.Count; i++)
            {
                if (string.Equals(_items[i].Key, key, StringComparison.OrdinalIgnoreCase))
                {
                    var v = _items[i].Value;
                    return v.Length == 0 ? def : v;
                }
            }
            return def;
        }

        public void Set(string key, string value)
        {
            for (int i = 0; i < _items.Count; i++)
            {
                if (string.Equals(_items[i].Key, key, StringComparison.OrdinalIgnoreCase))
                {
                    _items[i] = new KeyValuePair<string, string>(_items[i].Key, value);
                    return;
                }
            }
            _items.Add(new KeyValuePair<string, string>(key, value));
        }

        public int Int(string key, int def)
        {
            int v;
            return int.TryParse(Str(key, ""), out v) ? v : def;
        }

        public bool Bool(string key, bool def)
        {
            var v = Str(key, "").ToLowerInvariant();
            if (v == "1" || v == "true" || v == "yes") return true;
            if (v == "0" || v == "false" || v == "no") return false;
            return def;
        }

        public string[] List(string key, string def)
        {
            return Str(key, def).Split('|').Select(s => s.Trim()).Where(s => s.Length > 0).ToArray();
        }

        // PAT 用 DPAPI(CurrentUser) 加密后存本地，明文不落盘
        public string Token
        {
            get
            {
                var enc = Str("tokenDpapi", "");
                if (enc.Length == 0) return "";
                try
                {
                    var raw = ProtectedData.Unprotect(Convert.FromBase64String(enc), null, DataProtectionScope.CurrentUser);
                    return Encoding.UTF8.GetString(raw);
                }
                catch { return ""; }
            }
            set
            {
                var enc = Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, DataProtectionScope.CurrentUser));
                Set("tokenDpapi", enc);
                Save();
            }
        }

        public static Config CreateDefault(string path)
        {
            var cfg = new Config();
            cfg.Path = path;
            var d = new Dictionary<string, string>();
            d["sourceUrls"] = "https://cdn.jsdelivr.net/gh/LancelotRar/best-cf-ips@main/best-cf-ip-scanned-top200.txt|https://gh.ifeng369.top/https://raw.githubusercontent.com/LancelotRar/best-cf-ips/main/best-cf-ip-scanned-top200.txt|https://raw.githubusercontent.com/LancelotRar/best-cf-ips/main/best-cf-ip-scanned-top200.txt";
            d["probeHost"] = "best-cf-ip.ifeng369.top";
            d["probePath"] = "/cdn-cgi/trace";
            d["concurrency"] = "32";
            d["connectTimeoutMs"] = "2000";
            d["httpTimeoutMs"] = "4000";
            d["probeBudgetMs"] = "12000";
            d["round2Top"] = "60";
            d["maxTtfbMs"] = "6000";
            d["minPass"] = "15";
            d["topN"] = "30";
            d["repoOwner"] = "ifeng369";
            d["repoName"] = "best-cf-ip";
            d["repoBranch"] = "main";
            d["repoPath"] = "best-cf-ip.txt";
            d["commitMessage"] = "chore: update best-cf-ip.txt [skip ci]";
            d["tokenDpapi"] = "";
            d["hostsEnabled"] = "true";
            d["hostsDomains"] = "gh.ifeng369.top|docker.ifeng369.top|quay.ifeng369.top|gcr.ifeng369.top|ghcr.ifeng369.top|k8s.ifeng369.top|k8s-gcr.ifeng369.top|nvcr.ifeng369.top|cloudsmith.ifeng369.top|v2.ifeng369.top|best-cf-ip.ifeng369.top|abc.ifeng369.cc.cd|dash.cloudflare.com|www.cloudflare.com|developers.cloudflare.com";
            d["hostsVerify"] = "true";
            d["intervalMinutes"] = "60";
            d["runOnStart"] = "false";
            d["startMinimized"] = "false";
            d["logKeepDays"] = "14";
            d["githubDomains"] = GitHubHosts.DefaultDomains;
            d["githubDohUrls"] = GitHubHosts.DefaultDoh;
            d["githubMetaUrl"] = "https://api.github.com/meta";
            d["githubExtraSources"] = GitHubHosts.DefaultExtraSource;
            d["githubExtraCacheMinutes"] = "30";
            d["githubConcurrency"] = "6";
            d["githubProbeParallel"] = "8";
            d["githubWebProxy"] = "false";
            d["githubWebProxyPort"] = "443";
            d["githubWebProxyMode"] = "pac";
            d["githubWebProxySystemProxy"] = "true";
            d["githubGitProxy"] = "true";
            d["githubProxyPort"] = "8080";
            d["githubProxyDomains"] = string.Join("|", GitHubWebProxy.Known);
            d["githubWebProxyUpstream"] = "https://gh.ifeng369.top";
            d["githubConnectTimeoutMs"] = "1500";
            d["githubHttpTimeoutMs"] = "3500";
            d["githubAutoUpdate"] = "true";
            d["githubHostsIps"] = "3";
            d["githubHostsRefreshMinutes"] = "5";
            foreach (var kv in d) cfg._items.Add(new KeyValuePair<string, string>(kv.Key, kv.Value));
            cfg.Save();
            return cfg;
        }
    }

    internal class Logger
    {
        private readonly string _file;
        private readonly object _lock = new object();
        public event Action<string> Line;
        private static readonly Regex SecretRe = new Regex("(github_pat_|ghp_|gho_|ghu_)[A-Za-z0-9_]+", RegexOptions.Compiled);

        public Logger(string file) { _file = file; }

        public static string Mask(string s) { return string.IsNullOrEmpty(s) ? s : SecretRe.Replace(s, "$1****"); }

        public void Write(string msg)
        {
            var line = DateTime.Now.ToString("HH:mm:ss") + " " + Mask(msg);
            lock (_lock)
            {
                try
                {
                    var dir = Path.GetDirectoryName(_file);
                    if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                    File.AppendAllText(_file, DateTime.Now.ToString("yyyy-MM-dd ") + line + "\r\n", new UTF8Encoding(false));
                }
                catch { }
            }
            var h = Line;
            if (h != null) { try { h(line); } catch { } }
        }

        public static void Prune(string dir, int keepDays)
        {
            try
            {
                if (!Directory.Exists(dir)) return;
                var limit = DateTime.Now.AddDays(-keepDays);
                foreach (var f in Directory.GetFiles(dir, "cfip-*.log"))
                    if (File.GetLastWriteTime(f) < limit) File.Delete(f);
            }
            catch { }
        }
    }

    internal class Candidate
    {
        public string Addr;      // 1.2.3.4:443
        public string Ip;
        public int Port;
        public string Country;   // SG
        public string Rest;      // " 🇸🇬"
    }

    internal class ProbeResult
    {
        public Candidate Cand;
        public bool Ok;
        public string Err = "";
        public double ConnectMs;
        public double TlsMs;
        public double TtfbMs;
        public int Round = 1;

        public double Score { get { return TlsMs + TtfbMs; } }
    }

    internal class RunResult
    {
        public bool Success;
        public string Error = "";
        public int Candidates;
        public int Round1Pass;
        public int Round2Pass;
        public int Published;
        public string PublishState = "";
        public string BestIp = "";
        public double BestScore;
        public string Text = "";
        public bool HostsChanged;
        public string HostsIp = "";
        public List<ProbeResult> Top = new List<ProbeResult>();
    }

    internal static class Pipeline
    {
        // 172.64.149.89:443#SG 🇸🇬  /  104.17.20.215:443#US-102306-0001 🇺🇸
        private static readonly Regex EntryRe = new Regex(
            @"^(?<addr>\S+?:\d+)#\s*(?<cc>[A-Za-z]{2,3})(?:-(?<batch>\d{6}))?(?:-(?<seq>\d+))?(?<rest>\s.*)?$",
            RegexOptions.Compiled);

        public static async Task<RunResult> Run(Config cfg, Logger log, bool publish, bool updateHosts, Action<ProbeResult> onEach)
        {
            var r = new RunResult();
            try
            {
                log.Write("=== 开始一轮检测 ===");
                string text = null, usedUrl = null;
                foreach (var url in cfg.List("sourceUrls", ""))
                {
                    try
                    {
                        text = await FetchText(url, log);
                        usedUrl = url;
                        break;
                    }
                    catch (Exception ex)
                    {
                        log.Write("[warn] 源失败 " + url + " -> " + ex.Message);
                    }
                }
                if (text == null) throw new Exception("所有源地址均抓取失败");
                log.Write("源: " + usedUrl);

                var cands = Parse(text);
                r.Candidates = cands.Count;
                if (cands.Count == 0) throw new Exception("上游没有解析出任何 IP");
                log.Write("候选项 " + cands.Count + " 个，开始第一轮复测（并发 " + cfg.Int("concurrency", 32) + "）");

                var r1 = await ProbeAll(cfg, cands, 1, cfg.Int("concurrency", 32), log, onEach);
                r.Round1Pass = r1.Count(x => x.Ok);
                log.Write("第一轮通过 " + r.Round1Pass + "/" + cands.Count);

                var top1 = r1.Where(x => x.Ok && x.TtfbMs > 0 && x.TtfbMs <= cfg.Int("maxTtfbMs", 6000))
                             .OrderBy(x => x.Score).ToList();
                int r2top = cfg.Int("round2Top", 60);
                if (r2top > 0 && r2top < top1.Count) top1 = top1.Take(r2top).ToList();
                if (top1.Count == 0) throw new Exception("第一轮没有任何可用 IP");

                log.Write("第二轮复测前 " + top1.Count + " 个");
                var r2 = await ProbeAll(cfg, top1.Select(x => x.Cand).ToList(), 2, cfg.Int("round2Concurrency", 32), log, onEach);
                var good = r2.Where(x => x.Ok && x.TtfbMs > 0 && x.TtfbMs <= cfg.Int("maxTtfbMs", 6000))
                             .OrderBy(x => x.Score).ToList();
                r.Round2Pass = good.Count;
                log.Write("第二轮通过 " + good.Count);

                int minPass = cfg.Int("minPass", 15);
                if (good.Count < minPass) throw new Exception("达标 IP 只有 " + good.Count + " 个（阈值 " + minPass + "），本轮作废，不覆盖远端");

                int topN = cfg.Int("topN", 0);
                var chosen = (topN <= 0 || topN > good.Count) ? good.ToList() : good.Take(topN).ToList();
                r.Top = chosen;
                r.BestIp = chosen[0].Cand.Ip;
                r.BestScore = chosen[0].Score;
                r.Text = Compose(chosen, DateTime.Now);
                log.Write("最优 " + chosen[0].Cand.Addr + "  TLS " + chosen[0].TlsMs.ToString("0") + "ms  TTFB " + chosen[0].TtfbMs.ToString("0") + "ms");

                if (publish)
                {
                    r.PublishState = await GitHub.Publish(cfg, r.Text, log);
                    if (r.PublishState == "pushed") r.Published = 1;
                }
                else
                {
                    r.PublishState = "skipped";
                    log.Write("按参数跳过发布");
                }

                if (updateHosts && cfg.Bool("hostsEnabled", true))
                {
                    var current = HostsManager.ReadManagedIp(cfg);
                    var keep = good.FirstOrDefault(x => x.Cand.Ip == current);
                    // 抖动抑制：现用 IP 仍然可用且不垫底就保留
                    string pickIp;
                    string pickWhy;
                    if (keep != null && keep.Score <= chosen[0].Score * 1.6)
                    {
                        pickIp = keep.Cand.Ip; pickWhy = "沿用现用 IP（仍达标）";
                    }
                    else
                    {
                        pickIp = chosen[0].Cand.Ip; pickWhy = "切换到最优 IP";
                    }
                    log.Write("hosts: " + pickWhy + " -> " + pickIp);
                    var res = HostsManager.Apply(cfg, pickIp, log);
                    r.HostsChanged = res.Changed;
                    r.HostsIp = pickIp;
                    if (!res.Ok) log.Write("[error] hosts 更新失败: " + res.Message);
                }

                r.Success = true;
                log.Write("=== 本轮完成 ===");
            }
            catch (Exception ex)
            {
                r.Success = false;
                r.Error = ex.Message;
                log.Write("[error] " + ex.Message);
            }
            return r;
        }

        public static List<Candidate> Parse(string text)
        {
            var list = new List<Candidate>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                var m = EntryRe.Match(line);
                if (!m.Success) continue;
                var addr = m.Groups["addr"].Value;
                var i = addr.LastIndexOf(':');
                if (i <= 0) continue;
                int port;
                if (!int.TryParse(addr.Substring(i + 1), out port)) continue;
                var ip = addr.Substring(0, i);
                if (!seen.Add(ip + ":" + port)) continue;
                list.Add(new Candidate
                {
                    Addr = addr,
                    Ip = ip,
                    Port = port,
                    Country = m.Groups["cc"].Value.ToUpperInvariant(),
                    Rest = m.Groups["rest"].Success ? m.Groups["rest"].Value : ""
                });
            }
            return list;
        }

        public static string Compose(List<ProbeResult> list, DateTime now)
        {
            var sb = new StringBuilder();
            sb.Append("# ").Append(list.Count).Append(" best cf ips scanned at ").Append(now.ToString("yyyy-MM-dd HH:mm")).Append('\n');
            var batch = now.ToString("MMddHH");
            for (int i = 0; i < list.Count; i++)
            {
                sb.Append(list[i].Cand.Addr).Append('#').Append(list[i].Cand.Country).Append('-').Append(batch)
                  .Append('-').Append((i + 1).ToString("0000")).Append(list[i].Cand.Rest).Append('\n');
            }
            return sb.ToString();
        }

        public static string DataOnly(string text)
        {
            if (text == null) return "";
            var lines = text.Replace("\r\n", "\n").Split('\n').Select(s => s.Trim()).Where(s => s.Length > 0 && !s.StartsWith("#"));
            return string.Join("\n", lines.ToArray());
        }

        private static async Task<List<ProbeResult>> ProbeAll(Config cfg, List<Candidate> cands, int round, int conc, Logger log, Action<ProbeResult> onEach)
        {
            conc = Math.Max(1, conc);
            var sem = new SemaphoreSlim(conc);
            var tasks = new List<Task<ProbeResult>>();
            foreach (var c in cands)
            {
                var cand = c;
                tasks.Add(Task.Run(async () =>
                {
                    await sem.WaitAsync().ConfigureAwait(false);
                    try
                    {
                        var pr = await ProbeOne(cfg, cand, round).ConfigureAwait(false);
                        if (onEach != null) { try { onEach(pr); } catch { } }
                        return pr;
                    }
                    finally { sem.Release(); }
                }));
            }
            var all = await Task.WhenAll(tasks).ConfigureAwait(false);
            return all.ToList();
        }

        private static async Task<ProbeResult> ProbeOne(Config cfg, Candidate cand, int round)
        {
            var res = new ProbeResult { Cand = cand, Round = round };
            int budget = cfg.Int("probeBudgetMs", 12000);
            var task = Task.Run(() => ProbeSync(cfg, cand, res));
            var done = await Task.WhenAny(task, Task.Delay(budget)).ConfigureAwait(false);
            if (done != task)
            {
                res.Ok = false;
                res.Err = "超出总预算";
                return res;
            }
            return res;
        }

        private static void ProbeSync(Config cfg, Candidate cand, ProbeResult res)
        {
            var sw = new Stopwatch();
            try
            {
                using (var sock = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
                {
                    sw.Start();
                    var ar = sock.BeginConnect(cand.Ip, cand.Port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(cfg.Int("connectTimeoutMs", 2000)))
                        throw new TimeoutException("TCP 连接超时");
                    sock.EndConnect(ar);
                    res.ConnectMs = sw.Elapsed.TotalMilliseconds;
                    if (!sock.Connected) throw new Exception("TCP 未连通");

                    int ioTimeout = cfg.Int("httpTimeoutMs", 4000);
                    sock.ReceiveTimeout = ioTimeout;
                    sock.SendTimeout = ioTimeout;

                    using (var ns = new NetworkStream(sock, false))
                    using (var ssl = new SslStream(ns, false))
                    {
                        sw.Restart();
                        ssl.AuthenticateAsClient(cfg.Str("probeHost", "best-cf-ip.ifeng369.top"));
                        res.TlsMs = sw.Elapsed.TotalMilliseconds;

                        var host = cfg.Str("probeHost", "best-cf-ip.ifeng369.top");
                        var path = cfg.Str("probePath", "/cdn-cgi/trace");
                        var req = "GET " + path + " HTTP/1.1\r\nHost: " + host +
                                  "\r\nUser-Agent: cfip-client/1.0\r\nAccept: */*\r\nAccept-Encoding: identity\r\nConnection: close\r\n\r\n";
                        var reqBytes = Encoding.ASCII.GetBytes(req);
                        sw.Restart();
                        ssl.Write(reqBytes, 0, reqBytes.Length);
                        ssl.Flush();

                        var buf = new byte[4096];
                        var ms = new MemoryStream();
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

                        var body = Encoding.ASCII.GetString(ms.ToArray());
                        if (body.IndexOf(" 200 ", StringComparison.Ordinal) < 0 && !body.StartsWith("HTTP/1.1 200"))
                            throw new Exception("HTTP 状态异常");
                        if (body.IndexOf("colo=", StringComparison.Ordinal) < 0)
                            throw new Exception("响应内容不含 colo");
                        res.Ok = true;
                    }
                }
            }
            catch (Exception ex)
            {
                res.Ok = false;
                res.Err = ex.Message;
            }
        }

        private static async Task<string> FetchText(string url, Logger log)
        {
            using (var http = HttpClientFactory.Create(null))
            {
                Exception last = null;
                for (int attempt = 1; attempt <= 3; attempt++)
                {
                    try
                    {
                        var resp = await http.GetAsync(url).ConfigureAwait(false);
                        if (!resp.IsSuccessStatusCode) throw new Exception("HTTP " + (int)resp.StatusCode);
                        var text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                        if (text == null || text.Trim().Length == 0) throw new Exception("内容为空");
                        return text.TrimStart('\uFEFF');
                    }
                    catch (Exception ex)
                    {
                        last = ex;
                    }
                    if (attempt < 3) await Task.Delay(1000 * attempt).ConfigureAwait(false);
                }
                throw new Exception(last == null ? "未知错误" : last.Message);
            }
        }
    }

    internal static class HttpClientFactory
    {
        public static HttpClient Create(string token)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;
            var h = new HttpClient();
            h.Timeout = TimeSpan.FromSeconds(30);
            h.DefaultRequestHeaders.UserAgent.ParseAdd("cfip-client/1.0");
            h.DefaultRequestHeaders.Add("Accept", "application/vnd.github+json");
            if (!string.IsNullOrEmpty(token)) h.DefaultRequestHeaders.Add("Authorization", "Bearer " + token);
            return h;
        }
    }

    internal static class GitHub
    {
        public static async Task<string> Publish(Config cfg, string text, Logger log)
        {
            var token = cfg.Token;
            if (token.Length == 0) throw new Exception("没有配置 GitHub token，无法发布");
            var owner = cfg.Str("repoOwner", "ifeng369");
            var repo = cfg.Str("repoName", "best-cf-ip");
            var branch = cfg.Str("repoBranch", "main");
            var path = cfg.Str("repoPath", "best-cf-ip.txt");
            var url = "https://api.github.com/repos/" + owner + "/" + repo + "/contents/" + Uri.EscapeDataString(path);

            using (var http = HttpClientFactory.Create(token))
            {
                var get = await http.GetAsync(url + "?ref=" + Uri.EscapeDataString(branch)).ConfigureAwait(false);
                string sha = null;
                string remoteText = null;
                var getBody = await get.Content.ReadAsStringAsync().ConfigureAwait(false);
                if (get.IsSuccessStatusCode)
                {
                    sha = JsonString(getBody, "sha");
                    var content = JsonString(getBody, "content");
                    if (content != null)
                    {
                        try { remoteText = Encoding.UTF8.GetString(Convert.FromBase64String(content.Replace("\\n", "").Replace("\n", ""))); }
                        catch { }
                    }
                }
                else if ((int)get.StatusCode != 404)
                {
                    throw new Exception("读取远端失败 HTTP " + (int)get.StatusCode + ": " + Trim(getBody, 200));
                }

                if (remoteText != null && Pipeline.DataOnly(remoteText) == Pipeline.DataOnly(text))
                {
                    log.Write("远端列表与本地一致，跳过提交");
                    return "unchanged";
                }

                var payload = "{\"message\":" + JsonEscape(cfg.Str("commitMessage", "chore: update best-cf-ip.txt [skip ci]")) +
                              ",\"content\":" + JsonEscape(Convert.ToBase64String(Encoding.UTF8.GetBytes(text))) +
                              ",\"branch\":" + JsonEscape(branch) +
                              (sha != null ? ",\"sha\":" + JsonEscape(sha) : "") + "}";

                var put = await http.PutAsync(url, new StringContent(payload, Encoding.UTF8, "application/json")).ConfigureAwait(false);
                var putBody = await put.Content.ReadAsStringAsync().ConfigureAwait(false);
                if (!put.IsSuccessStatusCode)
                    throw new Exception("提交失败 HTTP " + (int)put.StatusCode + ": " + Trim(putBody, 300));
                log.Write("已提交 " + path + "（" + Pipeline.DataOnly(text).Split('\n').Length + " 行）");
                return "pushed";
            }
        }

        private static string Trim(string s, int n) { return s == null ? "" : (s.Length <= n ? s : s.Substring(0, n)); }

        private static string JsonString(string json, string key)
        {
            var m = Regex.Match(json, "\"" + key + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            if (!m.Success) return null;
            var v = m.Groups[1].Value;
            return v.Replace("\\\\", "\\").Replace("\\\"", "\"").Replace("\\/", "/");
        }

        private static string JsonEscape(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (var ch in s)
            {
                switch (ch)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < 0x20) sb.Append("\\u").Append(((int)ch).ToString("x4"));
                        else sb.Append(ch);
                        break;
                }
            }
            return sb.Append('"').ToString();
        }
    }

    internal static class HostsManager
    {
        private const string Begin = "# >>> best-cf-ip client managed (do not edit) >>>";
        private const string End = "# <<< best-cf-ip client managed <<<";
        private const string GhBegin = "# >>> github direct managed (do not edit) >>>";
        private const string GhEnd = "# <<< github direct managed <<<";
        private const string PxBegin = "# >>> github web proxy managed (do not edit) >>>";
        private const string PxEnd = "# <<< github web proxy managed <<<";

        public static string HostsPath
        {
            get { return Path.Combine(Environment.SystemDirectory, @"drivers\etc\hosts"); }
        }

        private static string[] Domains(Config cfg)
        {
            return cfg.List("hostsDomains", "").Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }

        public static string ReadManagedIp(Config cfg)
        {
            try
            {
                if (!File.Exists(HostsPath)) return null;
                var text = File.ReadAllText(HostsPath, Encoding.UTF8);
                var m = Regex.Match(text, Regex.Escape(Begin) + @"[\s\S]*?" + Regex.Escape(End));
                if (!m.Success) return null;
                var ip = Regex.Match(m.Value, @"^\s*(\d{1,3}(?:\.\d{1,3}){3})\s+\S+", RegexOptions.Multiline);
                return ip.Success ? ip.Groups[1].Value : null;
            }
            catch { return null; }
        }

        public class ApplyResult
        {
            public bool Ok;
            public bool Changed;
            public string Message = "";
        }

        public static ApplyResult Apply(Config cfg, string ip, Logger log)
        {
            var res = new ApplyResult();
            var path = HostsPath;
            Encoding enc;
            string text;
            if (!TryRead(path, out text, out enc))
            {
                res.Message = "无法读取 hosts";
                return res;
            }

            var nl = text.IndexOf("\r\n") >= 0 ? "\r\n" : "\n";
            var domains = Domains(cfg);
            var block = new StringBuilder();
            block.Append(Begin).Append(nl);
            foreach (var d in domains) block.Append(ip).Append(' ').Append(d).Append(nl);
            block.Append(End).Append(nl);

            var next = ReplaceBlock(text, Begin, End, block.ToString(), nl);
            if (next == text)
            {
                res.Ok = true;
                res.Changed = false;
                res.Message = "hosts 无需变更";
                return res;
            }

            try
            {
                Backup(path, log);
                File.WriteAllText(path, next, enc);
            }
            catch (Exception ex)
            {
                res.Message = "写入 hosts 失败: " + ex.Message;
                return res;
            }

            FlushDns();
            res.Ok = true;
            res.Changed = true;
            res.Message = "hosts 已更新为 " + ip + "（" + domains.Length + " 个域名）";
            log.Write(res.Message);

            if (cfg.Bool("hostsVerify", true))
            {
                var bad = 0;
                foreach (var d in domains)
                {
                    if (!Verify(d)) { bad++; log.Write("[warn] 校验失败: " + d); }
                }
                if (bad > domains.Length / 2)
                {
                    res.Ok = false;
                    res.Message = "hosts 校验失败 " + bad + "/" + domains.Length + "，保留写入但请人工确认";
                    log.Write("[error] " + res.Message);
                }
                else
                {
                    log.Write("hosts 校验通过（" + (domains.Length - bad) + "/" + domains.Length + "）");
                }
            }
            return res;
        }

        /// <summary>就地替换标记块（保持原有位置，不改变其它内容）；不存在则追加到末尾。</summary>
        private static string ReplaceBlock(string text, string begin, string end, string block, string nl)
        {
            var re = new Regex("(?m)^\\s*" + Regex.Escape(begin) + "[\\s\\S]*?" + Regex.Escape(end) + "\\s*(\\r?\\n)?");
            if (re.IsMatch(text))
            {
                return re.Replace(text, new MatchEvaluator(delegate(Match m) { return block; }), 1);
            }
            var trimmed = text.TrimEnd('\r', '\n');
            if (trimmed.Length == 0) return block;
            return trimmed + nl + nl + block;
        }

        /// <summary>读取 GitHub 专用块里的 域名 -> IP 映射。</summary>
        public static Dictionary<string, string> ReadGhManaged()
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!File.Exists(HostsPath)) return map;
                var text = File.ReadAllText(HostsPath, Encoding.UTF8);
                var m = Regex.Match(text, Regex.Escape(GhBegin) + "[\\s\\S]*?" + Regex.Escape(GhEnd));
                if (!m.Success) return map;
                foreach (Match line in Regex.Matches(m.Value, @"^[ \t]*(?<ip>\d{1,3}(?:\.\d{1,3}){3})[ \t]+(?<d>[^\s#]+)", RegexOptions.Multiline))
                {
                    var d = line.Groups["d"].Value;
                    if (!map.ContainsKey(d)) map[d] = line.Groups["ip"].Value; // 同域名多条时取第一条（首选）
                }
            }
            catch { }
            return map;
        }

        /// <summary>读取 GitHub 块的全部行（保持块内顺序，形如 "ip domain"）。</summary>
        public static List<string> ReadGhLines()
        {
            var lines = new List<string>();
            try
            {
                if (!File.Exists(HostsPath)) return lines;
                var text = File.ReadAllText(HostsPath, Encoding.UTF8);
                var m = Regex.Match(text, Regex.Escape(GhBegin) + "[\\s\\S]*?" + Regex.Escape(GhEnd));
                if (!m.Success) return lines;
                foreach (Match line in Regex.Matches(m.Value, @"^[ \t]*(?<ip>\d{1,3}(?:\.\d{1,3}){3})[ \t]+(?<d>[^\s#]+)", RegexOptions.Multiline))
                    lines.Add(line.Groups["ip"].Value + " " + line.Groups["d"].Value);
            }
            catch { }
            return lines;
        }

        /// <summary>写入 GitHub 专用块（每行 "ip domain"），与 Cloudflare 块互不影响。</summary>
        public static ApplyResult ApplyGh(Config cfg, List<string> lines, Logger log)
        {
            var res = new ApplyResult();
            var path = HostsPath;
            Encoding enc;
            string text;
            if (!TryRead(path, out text, out enc))
            {
                res.Message = "无法读取 hosts";
                return res;
            }

            var nl = text.IndexOf("\r\n") >= 0 ? "\r\n" : "\n";
            var block = new StringBuilder();
            block.Append(GhBegin).Append(nl);
            foreach (var l in lines) block.Append(l).Append(nl);
            block.Append(GhEnd).Append(nl);

            var next = ReplaceBlock(text, GhBegin, GhEnd, block.ToString(), nl);
            if (next == text)
            {
                res.Ok = true;
                res.Changed = false;
                res.Message = "GitHub hosts 无需变更";
                return res;
            }

            try
            {
                Backup(path, log);
                File.WriteAllText(path, next, enc);
            }
            catch (Exception ex)
            {
                res.Message = "写入 hosts 失败: " + ex.Message;
                return res;
            }

            FlushDns();
            res.Ok = true;
            res.Changed = true;
            res.Message = "GitHub hosts 已更新（" + lines.Count + " 个域名）";
            log.Write(res.Message);
            return res;
        }

        public static ApplyResult ApplyWebProxy(Config cfg, List<string> lines, Logger log)
        {
            var res = new ApplyResult();
            var path = HostsPath;
            Encoding enc;
            string text;
            if (!TryRead(path, out text, out enc)) { res.Message = "无法读取 hosts"; return res; }

            var nl = text.IndexOf("\r\n") >= 0 ? "\r\n" : "\n";
            string next;
            if (lines == null || lines.Count == 0)
            {
                next = Regex.Replace(text,
                    Regex.Escape(PxBegin) + "[\\s\\S]*?" + Regex.Escape(PxEnd) + "\\s*(\\r?\\n)?", "");
            }
            else
            {
                var block = new StringBuilder();
                block.Append(PxBegin).Append(nl);
                foreach (var l in lines) block.Append(l).Append(nl);
                block.Append(PxEnd).Append(nl);
                next = ReplaceBlock(text, PxBegin, PxEnd, block.ToString(), nl);
            }

            if (next == text) { res.Ok = true; res.Message = "网页代理 hosts 无需变更"; return res; }

            try
            {
                Backup(path, log);
                File.WriteAllText(path, next, enc);
            }
            catch (Exception ex) { res.Message = "写入 hosts 失败: " + ex.Message; return res; }

            FlushDns();
            res.Ok = true;
            res.Changed = true;
            res.Message = (lines == null || lines.Count == 0)
                ? "已移除 GitHub 网页代理 hosts 记录"
                : "已写入 GitHub 网页代理 hosts（" + lines.Count + " 条）";
            log.Write(res.Message);
            return res;
        }

        /// <summary>启用了网页代理时，这些域名走 127.0.0.1，不再写直连 IP。</summary>
        public static bool IsProxiedDomain(Config cfg, string domain)
        {
            if (!cfg.Bool("githubWebProxy", false)) return false;
            return GitHubWebProxy.Covers(cfg, domain);
        }

        private static bool Verify(string domain)
        {
            // 只验证“该 IP 能否正常服务这个域名”：走边缘的 /cdn-cgi/trace，不经过 worker，
            // 避免 worker 自身 5xx（如部分别名根路径返回 530）被误判成 IP 故障。
            try
            {
                using (var http = HttpClientFactory.Create(null))
                {
                    http.Timeout = TimeSpan.FromSeconds(10);
                    var resp = http.GetAsync("https://" + domain + "/cdn-cgi/trace").GetAwaiter().GetResult();
                    return (int)resp.StatusCode == 200;
                }
            }
            catch
            {
                return false;
            }
        }

        private static void FlushDns()
        {
            try
            {
                var psi = new ProcessStartInfo("ipconfig", "/flushdns");
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                Process.Start(psi);
                Thread.Sleep(600);
            }
            catch { }
        }

        private static void Backup(string path, Logger log)
        {
            try
            {
                var dir = Path.Combine(Path.GetDirectoryName(path), "backup");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                var dst = Path.Combine(dir, "hosts." + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
                File.Copy(path, dst, true);
                var old = Directory.GetFiles(dir, "hosts.*").OrderByDescending(f => f).Skip(5).ToArray();
                foreach (var f in old) File.Delete(f);
            }
            catch (Exception ex) { log.Write("[warn] hosts 备份失败: " + ex.Message); }
        }

        private static bool TryRead(string path, out string text, out Encoding enc)
        {
            text = null;
            enc = new UTF8Encoding(false);
            try
            {
                var bytes = File.ReadAllBytes(path);
                if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                {
                    enc = new UTF8Encoding(true);
                    text = enc.GetString(bytes, 3, bytes.Length - 3);
                    return true;
                }
                try
                {
                    var strict = new UTF8Encoding(false, true);
                    text = strict.GetString(bytes);
                    enc = new UTF8Encoding(false);
                }
                catch
                {
                    enc = Encoding.Default;
                    text = enc.GetString(bytes);
                }
                return true;
            }
            catch { return false; }
        }
    }

    /// <summary>
    /// GitHub 直连 IP 探测：候选来自 api.github.com/meta 的官方段位 + 国内可用的 DoH 实查结果，
    /// 逐个用正确 SNI 建 TLS 连接并发出该域名对应的 HTTP 请求，取最快的可用 IP 写入 hosts。
    /// </summary>
    internal static class GitHubHosts
    {
        public const string DefaultDomains =
            "github.com|api.github.com|codeload.github.com|raw.githubusercontent.com|github.githubassets.com";

        // 只用 doh.pub：阿里/360 的 DoH 会返回 20.247.166.x / 57.155.223.x 这类被污染的地址，
        // 探测时能通、真实请求会挂住（实测 20.247.166.64 / 20.6.7.16 先 124ms 后全线超时）。
        public const string DefaultDoh = "https://doh.pub/dns-query";

        // 额外 hosts 源（标准 hosts 格式：IP 域名），多个用 | 分隔；raw 直连不稳会自动走 jsDelivr / gh 代理镜像。
        public const string DefaultExtraSource =
            "https://raw.githubusercontent.com/maxiaof/github-hosts/refs/heads/master/hosts|" +
            "https://raw.githubusercontent.com/ineo6/hosts/refs/heads/master/hosts";

        // 域名 -> { 探测路径, 可接受状态码 }：要求的状态必须是「只有真正服务该域名的边缘才会返回」，
        // 否则别的边缘回个 404 也会被当成可用（实测 185.199.x.153 pages 边缘冒充 raw 返回 404）
        private static readonly Dictionary<string, string[]> Known = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            { "github.com", new[] { "/", "200" } },
            { "api.github.com", new[] { "/rate_limit", "200" } },
            { "codeload.github.com", new[] { "/", "301" } },
            { "raw.githubusercontent.com", new[] { "/LancelotRar/best-cf-ips/main/best-cf-ip-scanned-top50.txt", "200" } },
            { "github.githubassets.com", new[] { "/", "301,404" } },
        };

        internal class GhProbe
        {
            public string Ip;
            public string Domain;
            public bool Ok;
            public string Err = "";
            public double TlsMs;
            public double TtfbMs;
            public long Bytes;
            public double Score { get { return TlsMs + TtfbMs; } }
        }

        public class GhResult
        {
            public bool Ok;
            public string Error = "";
            public int Domains;
            public int Probed;
            public bool HostsChanged;
            public string Message = "";
            public List<string> Chosen = new List<string>();
            public Dictionary<string, string> Map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>串行化：主窗定时器、--gh 和弹窗可能同时触发。</summary>
        internal static readonly object Gate = new object();

        public static GhResult Run(Config cfg, Logger log)
        {
            lock (Gate) { return RunCore(cfg, log); }
        }

        private static GhResult RunCore(Config cfg, Logger log)
        {
            var r = new GhResult();
            try
            {
                var domains = cfg.List("githubDomains", DefaultDomains);
                if (domains.Length == 0) throw new Exception("githubDomains 为空");
                log.Write("=== GitHub hosts 检测开始（" + domains.Length + " 个域名）===");

                var meta = FetchMeta(cfg, log);
                var extras = FetchExtraHosts(cfg, log);
                var prev = HostsManager.ReadGhManaged();
                int conc = Math.Max(2, cfg.Int("githubConcurrency", 16));
                var lines = new List<string>();
                int probed = 0;

                foreach (var d in domains)
                {
                    var cands = new List<string>();
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    string old;
                    if (prev.TryGetValue(d, out old)) if (seen.Add(old)) cands.Add(old);
                    // 种子优先：长期实测可用的边缘，DoH/meta 只做兜底（它们常返回“探测能过、真实连不上”的地址）
                    foreach (var ip in Seeds) if (seen.Add(ip)) cands.Add(ip);
                    foreach (var ip in DohLookup(cfg, d, log)) if (seen.Add(ip)) cands.Add(ip);
                    List<string> extraIps;
                    if (extras.TryGetValue(d, out extraIps)) foreach (var ip in extraIps) if (seen.Add(ip)) cands.Add(ip);
                    foreach (var ip in meta) if (seen.Add(ip)) cands.Add(ip);

                    var passed = ProbeDomain(cfg, d, cands, conc, log);
                    probed += Math.Min(cands.Count, 24);

                    // 该组一个可用 IP 都没有：间隔后整组重测一次（抖动量大多个候选全灭）
                    if (passed.Count == 0)
                    {
                        log.Write("[retry] " + d + " 本轮无可用 IP，重测一次");
                        Thread.Sleep(800);
                        passed = ProbeDomain(cfg, d, cands, conc, log);
                        probed += Math.Min(cands.Count, 24);
                    }

                    if (passed.Count == 0)
                    {
                        if (old != null)
                        {
                            lines.Add(old + " " + d);
                            log.Write("[warn] " + d + " 本轮无可用 IP，保留原 " + old);
                        }
                        else
                        {
                            log.Write("[warn] " + d + " 无可用 IP（候选 " + cands.Count + "）");
                        }
                        continue;
                    }

                    var best = passed[0];
                    var pick = best;
                    if (old != null)
                    {
                        var keep = passed.FirstOrDefault(x => x.Ip == old);
                        // 现用 IP 可能只是瞬时抖动，失败时单独补测一次
                        if (keep == null)
                        {
                            var retry = Probe(cfg, d, old);
                            if (retry.Ok)
                            {
                                keep = retry;
                                log.Write("  [retry] " + d + " 原 IP " + old + " 复测通过（TLS " + retry.TlsMs.ToString("0") + "ms）");
                            }
                        }
                        // 抖动抑制：现用 IP 仍然可用且不离谱就保留
                        if (keep != null && keep.Score <= best.Score * 2.2) pick = keep;
                    }
                    // 二次确认：同一个 IP 再打一次，避免“探测通、真实请求挂住”的地址
                    pick = ConfirmPick(cfg, d, passed, pick, log);
                    // 非种子候选（DoH/meta 里冒出来的）只在没有任何现成可用时才会被选中，
                    // 这类地址经常“探测通、真实连不上”，宁可不换也不要写坏
                    if (old != null && Array.IndexOf(Seeds, pick.Ip) < 0)
                    {
                        // 原 IP 还能通就保持，不通才用它兜底
                        var reOld = Probe(cfg, d, old);
                        if (reOld.Ok)
                        {
                            log.Write("  " + d + " -> 非种子候选 " + pick.Ip + " 不可靠，保持原 IP " + old);
                            pick = reOld;
                        }
                    }
                    // 每个域名写多条：Windows 会按顺序尝试，一条挂了不至于整站打不开
                    var ips = new List<string> { pick.Ip };
                    int maxIps = Math.Max(1, cfg.Int("githubHostsIps", 3));
                    foreach (var cand in passed)
                    {
                        if (ips.Count >= maxIps) break;
                        if (ips.Contains(cand.Ip)) continue;
                        ips.Add(cand.Ip);
                    }
                    r.Map[d] = pick.Ip;
                    if (!HostsManager.IsProxiedDomain(cfg, d))
                        foreach (var ipx in ips) lines.Add(ipx + " " + d);
                    log.Write("  " + d + " -> " + string.Join(" / ", ips.ToArray()) + "（TLS " + pick.TlsMs.ToString("0") + "ms  TTFB " + pick.TtfbMs.ToString("0") + "ms" +
                              (pick == best ? "" : "，沿用") + "）");
                }

                r.Domains = domains.Length;
                r.Probed = probed;
                if (lines.Count == 0) throw new Exception("所有域名都没有可用 IP，未改动 hosts");
                r.Chosen = lines;

                var res = HostsManager.ApplyGh(cfg, lines, log);
                r.HostsChanged = res.Changed;
                r.Message = res.Message;
                r.Ok = res.Ok;
                if (!res.Ok) log.Write("[error] " + res.Message);

                // 写入后按真实域名再走一遍：探测通过但实际请求挂住的地址会被剔除
                if (res.Ok && lines.Count > 0)
                {
                    bool changed = false;
                    var order = new List<string>();
                    var byDom = new Dictionary<string, List<string>>();
                    var prevByDom = new Dictionary<string, List<string>>();
                    foreach (var pl in HostsManager.ReadGhLines())
                    {
                        int sp1 = pl.IndexOf(' ');
                        if (sp1 <= 0) continue;
                        var pdom = pl.Substring(sp1 + 1).Trim();
                        if (!prevByDom.ContainsKey(pdom)) prevByDom[pdom] = new List<string>();
                        prevByDom[pdom].Add(pl.Substring(0, sp1));
                    }
                    foreach (var line in lines)
                    {
                        int sp0 = line.IndexOf(' ');
                        var ip0 = line.Substring(0, sp0);
                        var dom0 = line.Substring(sp0 + 1).Trim();
                        if (!byDom.ContainsKey(dom0)) { byDom[dom0] = new List<string>(); order.Add(dom0); }
                        byDom[dom0].Add(ip0);
                    }

                    var finalLines = new List<string>();
                    r.Map.Clear();
                    foreach (var dom in order)
                    {
                        var okIps = new List<string>();
                        foreach (var ipx in byDom[dom])
                        {
                            var check = Probe(cfg, dom, ipx);
                            for (int attempt = 0; attempt < 2 && !check.Ok; attempt++)
                            {
                                System.Threading.Thread.Sleep(1200);
                                check = Probe(cfg, dom, ipx);
                            }
                            if (check.Ok) okIps.Add(ipx);
                            else log.Write("[warn] " + dom + " -> " + ipx + " 校验未通过（" + check.Err + "）");
                        }
                        if (okIps.Count == 0)
                        {
                            // 全挂了：优先退回上轮 IP，否则保留首选（删掉只能退回被污染的 DNS）
                            string oldIp;
                            if (prev.TryGetValue(dom, out oldIp) && Probe(cfg, dom, oldIp).Ok) okIps.Add(oldIp);
                            else if (byDom[dom].Count > 0) okIps.Add(byDom[dom][0]);
                        }
                        // 抖动时不让条目越跑越少：用本轮候选与上轮条目补齐到 githubHostsIps 条
                        int want = Math.Max(1, cfg.Int("githubHostsIps", 3));
                        var extra = new List<string>();
                        foreach (var ipx in byDom[dom]) if (!okIps.Contains(ipx)) extra.Add(ipx);
                        List<string> prevList;
                        if (prevByDom.TryGetValue(dom, out prevList))
                            foreach (var ipx in prevList) if (!okIps.Contains(ipx) && !extra.Contains(ipx)) extra.Add(ipx);
                        foreach (var ipx in extra)
                        {
                            if (okIps.Count >= want) break;
                            okIps.Add(ipx);
                        }
                        if (okIps.Count > 0) r.Map[dom] = okIps[0];
                        if (!HostsManager.IsProxiedDomain(cfg, dom))
                            foreach (var ipx in okIps) finalLines.Add(ipx + " " + dom);
                    }

                    if (!finalLines.SequenceEqual(lines)) changed = true;
                    lines = finalLines;
                    if (changed)
                    {
                        var res2 = HostsManager.ApplyGh(cfg, lines, log);
                        r.HostsChanged = r.HostsChanged || res2.Changed;
                        r.Ok = r.Ok && res2.Ok;
                    }
                }
                log.Write("=== GitHub hosts 完成：可用 " + r.Map.Count + "/" + domains.Length + " 个域名 ===");
            }
            catch (Exception ex)
            {
                r.Ok = false;
                r.Error = ex.Message;
                log.Write("[error] GitHub hosts: " + ex.Message);
            }
            return r;
        }

        /// <summary>官方段位：api.github.com/meta 的 web/api/git/pages，展开成候选 IP。</summary>
        private static List<string> FetchMeta(Config cfg, Logger log)
        {
            var list = new List<string>();
            try
            {
                var url = cfg.Str("githubMetaUrl", "https://api.github.com/meta");
                string body;
                using (var http = HttpClientFactory.Create(null))
                {
                    http.Timeout = TimeSpan.FromSeconds(15);
                    body = http.GetStringAsync(url).GetAwaiter().GetResult();
                }
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var key in new[] { "web", "api", "git", "pages" })
                {
                    var m = Regex.Match(body, "\"" + key + "\"\\s*:\\s*\\[(?<body>[^\\]]*)\\]");
                    if (!m.Success) continue;
                    foreach (Match e in Regex.Matches(m.Groups["body"].Value, "\"(?<v>[^\"]+)\""))
                    {
                        var v = e.Groups["v"].Value;
                        if (v.IndexOf(':') >= 0) continue; // IPv6 跳过
                        var tmp = new List<string>();
                        ExpandCidr(v, tmp);
                        foreach (var ip in tmp) if (seen.Add(ip)) list.Add(ip);
                    }
                }
                list = list.OrderBy(Rank).ToList();
                log.Write("meta: " + list.Count + " 个候选（已按亚太优先排序）");
            }
            catch (Exception ex)
            {
                log.Write("[warn] 读取 GitHub meta 失败: " + ex.Message);
            }
            return list;
        }

        private static int Rank(string ip)
        {
            if (ip.StartsWith("20.6.7.")) return 0;
            if (ip.StartsWith("20.205.243.")) return 1;
            if (ip.StartsWith("185.199.")) return 2;
            if (ip.StartsWith("140.82.")) return 3;
            if (ip.StartsWith("192.30.")) return 4;
            if (ip.StartsWith("20.")) return 5;
            // 这两个段实测会“探测通过、真实请求挂住”，排到最后
            if (ip.StartsWith("57.155.223.")) return 8;
            if (ip.StartsWith("20.247.166.")) return 9;
            return 6;
        }

        private static void ExpandCidr(string cidr, List<string> into)
        {
            var parts = cidr.Split('/');
            IPAddress addr;
            if (!IPAddress.TryParse(parts[0], out addr)) return;
            if (addr.AddressFamily != AddressFamily.InterNetwork) return;
            int bits = 32;
            if (parts.Length > 1) { if (!int.TryParse(parts[1], out bits)) bits = 32; }
            var b = addr.GetAddressBytes();
            var v = ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
            int count = bits >= 31 ? (bits == 32 ? 1 : 2) : (1 << (32 - bits));
            if (bits <= 22)
            {
                // 大段只取样：GitHub 在 /24 内的偏移固定，取常见服务的落点
                var offs = new[] { 3, 5, 6, 9, 16, 17, 133, 153, 215 };
                foreach (var o in offs) if (o < count) into.Add(ToIp(v + (uint)o));
                return;
            }
            for (int i = 0; i < count; i++) into.Add(ToIp(v + (uint)i));
        }

        private static string ToIp(uint v)
        {
            return ((v >> 24) & 255) + "." + ((v >> 16) & 255) + "." + ((v >> 8) & 255) + "." + (v & 255);
        }

        /// <summary>DoH 实查该域名当前的 A 记录（cloudflare/google 在本机不可达，用国内三家兜底）。</summary>
        /// <summary>额外 hosts 源：标准 hosts 格式（IP 域名），按域名分组；失败只记 warn。</summary>
        internal static Dictionary<string, List<string>> FetchExtraHosts(Config cfg, Logger log)
        {
            var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            int ttlMin = Math.Max(0, cfg.Int("githubExtraCacheMinutes", 30));
            string cachePath = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "gh-extra-cache.ini");

            if (ttlMin > 0 && LoadExtraCache(cachePath, ttlMin, map, log)) return map;

            var urls = cfg.List("githubExtraSources", DefaultExtraSource);
            foreach (var u in urls)
            {
                if (string.IsNullOrEmpty(u)) continue;
                var got = false;
                foreach (var cand in MirrorUrls(u))
                {
                    try
                    {
                        var text = GetText(cand, cfg.Int("githubHttpTimeoutMs", 3500) * 2);
                        int n = 0;
                        foreach (var line in text.Replace("\r", "").Split('\n'))
                            if (AddHostsLine(map, line)) n += 1;
                        got = true;
                        log.Write("  [extra] " + cand + " 解析 " + n + " 条");
                        break;
                    }
                    catch (Exception ex) { log.Write("  [warn] 额外源失败 " + cand + "：" + ex.Message); }
                }
                if (!got) log.Write("  [warn] 额外源全部镜像失败：" + u);
            }

            if (ttlMin > 0 && map.Count > 0) SaveExtraCache(cachePath, map, log);
            return map;
        }

        /// <summary>解析一行 hosts：IP 域名；成功返回 true。</summary>
        private static bool AddHostsLine(Dictionary<string, List<string>> map, string line)
        {
            var s = (line ?? "").Trim();
            if (s.Length == 0 || s.StartsWith("#")) return false;
            int hash = s.IndexOf('#');
            if (hash > 0) s = s.Substring(0, hash).Trim();
            var m = Regex.Match(s, @"^(?<ip>\d{1,3}(?:\.\d{1,3}){3})\s+(?<d>[^\s]+)");
            if (!m.Success) return false;
            var d = m.Groups["d"].Value.ToLowerInvariant();
            List<string> list;
            if (!map.TryGetValue(d, out list)) { list = new List<string>(); map[d] = list; }
            var ip = m.Groups["ip"].Value;
            if (list.Contains(ip)) return false;
            list.Add(ip);
            return true;
        }

        private static bool LoadExtraCache(string path, int ttlMin, Dictionary<string, List<string>> map, Logger log)
        {
            try
            {
                if (!File.Exists(path)) return false;
                var lines = File.ReadAllLines(path, Encoding.UTF8);
                long ticks = 0;
                if (lines.Length == 0 || !lines[0].StartsWith("time=")) return false;
                long.TryParse(lines[0].Substring(5).Trim(), out ticks);
                if (ticks <= 0) return false;
                var age = DateTime.Now - new DateTime(ticks);
                if (age.TotalMinutes < 0 || age.TotalMinutes >= ttlMin) return false;
                for (int i = 1; i < lines.Length; i++) AddHostsLine(map, lines[i]);
                if (map.Count == 0) return false;
                log.Write("  [extra] 使用本地缓存（" + map.Count + " 个域名，剩余 " + (int)(ttlMin - age.TotalMinutes) + " 分钟）");
                return true;
            }
            catch { return false; }
        }

        private static void SaveExtraCache(string path, Dictionary<string, List<string>> map, Logger log)
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("time=" + DateTime.Now.Ticks);
                foreach (var kv in map) foreach (var ip in kv.Value) sb.AppendLine(ip + " " + kv.Key);
                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception ex) { log.Write("  [warn] 写额外源缓存失败：" + ex.Message); }
        }

        /// <summary>raw.githubusercontent.com 的地址额外尝试 jsDelivr 与自有 gh 代理。</summary>
        private static IEnumerable<string> MirrorUrls(string url)
        {
            // 顺序：自有 gh 代理 → jsDelivr → 原始 raw（本机直连 raw 常超时，放最后）
            yield return "https://gh.ifeng369.top/" + url;
            var m = Regex.Match(url, @"^https?://raw\.githubusercontent\.com/(?<owner>[^/]+)/(?<repo>[^/]+)/(?:refs/heads/)?(?<branch>[^/]+)/(?<path>.+)$");
            if (m.Success)
                yield return "https://cdn.jsdelivr.net/gh/" + m.Groups["owner"].Value + "/" + m.Groups["repo"].Value +
                             "@" + m.Groups["branch"].Value + "/" + m.Groups["path"].Value;
            yield return url;
        }

        private static string GetText(string url, int timeoutMs)
        {
            using (var http = HttpClientFactory.Create(null))
            using (var cts = new CancellationTokenSource(Math.Max(2000, timeoutMs)))
            {
                using (var resp = http.GetAsync(url, cts.Token).GetAwaiter().GetResult())
                {
                    if (!resp.IsSuccessStatusCode) throw new Exception("HTTP " + (int)resp.StatusCode);
                    return resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                }
            }
        }

        private static List<string> DohLookup(Config cfg, string domain, Logger log)
        {
            var ips = new List<string>();
            foreach (var baseUrl in cfg.List("githubDohUrls", DefaultDoh))
            {
                try
                {
                    var url = baseUrl + (baseUrl.IndexOf('?') >= 0 ? "&" : "?") + "name=" + domain + "&type=A";
                    using (var http = HttpClientFactory.Create(null))
                    {
                        http.Timeout = TimeSpan.FromSeconds(8);
                        http.DefaultRequestHeaders.Remove("Accept");
                        http.DefaultRequestHeaders.Add("Accept", "application/dns-json");
                        var body = http.GetStringAsync(url).GetAwaiter().GetResult();
                        foreach (Match m in Regex.Matches(body, "\"data\"\\s*:\\s*\"(?<ip>(?:\\d{1,3}\\.){3}\\d{1,3})\""))
                            ips.Add(m.Groups["ip"].Value);
                        if (ips.Count > 0)
                        {
                            log.Write("  DoH " + new Uri(baseUrl).Host + " " + domain + " -> " + string.Join(",", ips.ToArray()));
                            return ips;
                        }
                    }
                }
                catch (Exception ex)
                {
                    log.Write("[warn] DoH " + new Uri(baseUrl).Host + " 查询 " + domain + " 失败: " + ex.Message);
                }
            }
            return ips;
        }

        /// <summary>二次确认：同一个 IP 再打一次，避免“探测通、真实请求挂住”的地址。</summary>
        private static GhProbe ConfirmPick(Config cfg, string domain, List<GhProbe> passed, GhProbe preferred, Logger log)
        {
            if (preferred != null && Confirm(cfg, domain, preferred.Ip, log)) return preferred;
            foreach (var p in passed)
            {
                if (preferred != null && p.Ip == preferred.Ip) continue;
                if (Confirm(cfg, domain, p.Ip, log)) return p;
            }
            log.Write("[warn] " + domain + " 候选均未通过二次确认，沿用最优 " + passed[0].Ip);
            return passed[0];
        }

        private static bool Confirm(Config cfg, string domain, string ip, Logger log)
        {
            System.Threading.Thread.Sleep(300);
            var again = Probe(cfg, domain, ip);
            if (again.Ok) return true;
            log.Write("  [warn] " + domain + " " + ip + " 二次确认失败: " + again.Err);
            return false;
        }

        /// <summary>长期实测可用的 GitHub 边缘 IP，作为每轮的首批候选。</summary>
        private static readonly string[] Seeds =
        {
            "20.27.177.113",
            "20.247.166.64",
            "20.6.7.17",
            "20.205.243.168",
            "20.205.243.165",
            "140.82.112.3",
            "140.82.113.3",
            "185.199.108.133", "185.199.109.133", "185.199.110.133", "185.199.111.133",
            "185.199.108.153", "185.199.109.153",
            "185.199.108.215", "185.199.109.215",
        };

        /// <summary>分块探测，拿到 3 个可用就停（候选很多，没必要全测完）。</summary>
        private static List<GhProbe> ProbeDomain(Config cfg, string domain, List<string> cands, int conc, Logger log)
        {
            var passed = new List<GhProbe>();
            int idx = 0;
            int chunk = Math.Max(4, conc);
            while (idx < cands.Count && idx < 24 && passed.Count < 3)
            {
                var slice = cands.Skip(idx).Take(chunk).ToList();
                idx += slice.Count;
                var res = new List<GhProbe>();
                Parallel.ForEach(slice, new ParallelOptions { MaxDegreeOfParallelism = conc }, delegate(string ip)
                {
                    var p = Probe(cfg, domain, ip);
                    lock (res) { res.Add(p); }
                });
                foreach (var p in res) if (p.Ok) passed.Add(p);
                if (passed.Count == 0 && idx >= slice.Count)
                {
                    var errs = res.Where(x => !x.Ok).Take(4).Select(x => x.Ip + " " + x.Err).ToArray();
                    log.Write("  [debug] " + domain + " 前 " + idx + " 个候选全失败: " + string.Join(" | ", errs));
                }
            }
            return passed.OrderBy(x => x.Score).ToList();
        }

        /// <summary>汇总每个域名的全部候选 IP（上轮 hosts / DoH / 种子 / meta 段），供界面展示。</summary>
        internal static List<KeyValuePair<string, string>> BuildPool(Config cfg, Logger log, int perDomain)
        {
            var rows = new List<KeyValuePair<string, string>>();
            var domains = cfg.List("githubDomains", DefaultDomains);
            List<string> meta;
            try { meta = FetchMeta(cfg, log); } catch { meta = new List<string>(); }
            var extras = FetchExtraHosts(cfg, log);
            var prev = HostsManager.ReadGhLines();
            foreach (var d in domains)
            {
                var cands = new List<string>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var line in prev)
                {
                    int sp0 = line.IndexOf(' ');
                    if (sp0 <= 0) continue;
                    if (!string.Equals(line.Substring(sp0 + 1).Trim(), d, StringComparison.OrdinalIgnoreCase)) continue;
                    if (seen.Add(line.Substring(0, sp0))) cands.Add(line.Substring(0, sp0));
                }
                try { foreach (var ip in DohLookup(cfg, d, log)) if (seen.Add(ip)) cands.Add(ip); } catch { }
                List<string> extraIps;
                if (extras.TryGetValue(d, out extraIps)) foreach (var ip in extraIps) if (seen.Add(ip)) cands.Add(ip);
                foreach (var ip in Seeds) if (seen.Add(ip)) cands.Add(ip);
                foreach (var ip in meta) if (seen.Add(ip)) cands.Add(ip);
                for (int i = 0; i < cands.Count && i < perDomain; i++)
                    rows.Add(new KeyValuePair<string, string>(d, cands[i]));
            }
            return rows;
        }
        internal static GhProbe Probe(Config cfg, string domain, string ip)
        {
            var p = new GhProbe { Ip = ip, Domain = domain };
            string path = "/";
            string allowed = "";
            string[] spec;
            if (Known.TryGetValue(domain, out spec)) { path = spec[0]; allowed = spec[1]; }
            var okCodes = new HashSet<int>();
            foreach (var s in allowed.Split(',')) { int c; if (int.TryParse(s.Trim(), out c)) okCodes.Add(c); }

            var sw = new Stopwatch();
            try
            {
                using (var sock = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
                {
                    var ar = sock.BeginConnect(ip, 443, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(cfg.Int("githubConnectTimeoutMs", 1500)))
                        throw new TimeoutException("TCP 连接超时");
                    sock.EndConnect(ar);
                    int io = cfg.Int("githubHttpTimeoutMs", 3500);
                    sock.ReceiveTimeout = io;
                    sock.SendTimeout = io;

                    using (var ns = new NetworkStream(sock, false))
                    using (var ssl = new SslStream(ns, false))
                    {
                        sw.Start();
                        // GitHub 只接受 TLS1.2+，用默认的 SslProtocols.Default（含 TLS1.0）会握手失败（SSPI 错误）
                        ssl.AuthenticateAsClient(domain, null, SslProtocols.Tls12, false);
                        p.TlsMs = sw.Elapsed.TotalMilliseconds;

                        var req = "GET " + path + " HTTP/1.1\r\nHost: " + domain +
                                  "\r\nUser-Agent: Mozilla/5.0 (compatible; cfip-client/1.0)\r\nAccept: */*" +
                                  "\r\nAccept-Encoding: identity\r\nConnection: close\r\n\r\n";
                        var bytes = Encoding.ASCII.GetBytes(req);
                        sw.Restart();
                        ssl.Write(bytes, 0, bytes.Length);
                        ssl.Flush();

                        var buf = new byte[2048];
                        var head = new StringBuilder();
                        Exception readErr = null;
                        while (head.Length < 4096)
                        {
                            int n;
                            try { n = ssl.Read(buf, 0, buf.Length); }
                            catch (IOException iex) { readErr = iex; break; }
                            if (n <= 0) break;
                            if (p.TtfbMs == 0) p.TtfbMs = sw.Elapsed.TotalMilliseconds;
                            head.Append(Encoding.ASCII.GetString(buf, 0, n));
                            if (head.ToString().IndexOf("\r\n\r\n", StringComparison.Ordinal) >= 0) break;
                        }

                        var text = head.ToString();
                        int code = 0;
                        var mStatus = Regex.Match(text, @"^HTTP/\d(?:\.\d)?\s+(?<c>\d{3})");
                        if (mStatus.Success) int.TryParse(mStatus.Groups["c"].Value, out code);
                        if (code == 0)
                            throw new Exception("无 HTTP 响应（读到 " + head.Length + " 字符" +
                                (readErr != null ? "，读异常 " + readErr.Message : "") +
                                "，首段 " + (text.Length > 0 ? text.Substring(0, Math.Min(48, text.Length)).Replace("\r", "\\r").Replace("\n", "\\n") : "空") + "）");
                        if (okCodes.Count > 0 && !okCodes.Contains(code)) throw new Exception("HTTP " + code);

                        // 200 时把响应体也读完：能连上但传一半被掐的地址在这里暴露
                        if (code == 200)
                        {
                            int headEnd = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                            long bodyBytes = Math.Max(0, text.Length - (headEnd + 4));
                            long declared = -1;
                            var mlen = Regex.Match(text, @"(?im)^Content-Length:\s*(?<n>\d+)");
                            if (mlen.Success) long.TryParse(mlen.Groups["n"].Value, out declared);
                            sock.ReceiveTimeout = Math.Max(io, 8000);
                            var rbuf = new byte[8192];
                            while (bodyBytes < 262144)
                            {
                                int n;
                                try { n = ssl.Read(rbuf, 0, rbuf.Length); }
                                catch (IOException) { break; }
                                if (n <= 0) break;
                                bodyBytes += n;
                                if (declared >= 0 && bodyBytes >= declared) break;
                            }
                            if (bodyBytes == 0) throw new Exception("响应体为空");
                            if (declared > 0 && declared <= 262144 && bodyBytes < declared)
                                throw new Exception("响应体截断 " + bodyBytes + "/" + declared);
                            p.Bytes = bodyBytes;
                        }
                        p.Ok = true;
                    }
                }
            }
            catch (Exception ex)
            {
                p.Ok = false;
                p.Err = ex.Message + (ex.InnerException != null ? " / " + ex.InnerException.Message : "");
            }
            return p;
        }
    }

    /// <summary>开机启动：写 HKCU\Software\Microsoft\Windows\CurrentVersion\Run（不用计划任务）。</summary>
    internal static class StartupManager
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AppName = "cfip-client";

        public static bool IsEnabled() { return IsEnabled(AppName); }

        public static bool IsEnabled(string name)
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey))
                {
                    if (k == null) return false;
                    var v = k.GetValue(name) as string;
                    if (string.IsNullOrEmpty(v)) return false;
                    return v.Trim('"').Equals(ExePath(), StringComparison.OrdinalIgnoreCase);
                }
            }
            catch { return false; }
        }

        public static void Set(bool enabled) { Set(AppName, enabled); }

        public static void Set(string name, bool enabled)
        {
            using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (enabled) k.SetValue(name, "\"" + ExePath() + "\"", Microsoft.Win32.RegistryValueKind.String);
                else if (k.GetValue(name) != null) k.DeleteValue(name, false);
            }
        }

        public static string ExePath()
        {
            var p = System.Reflection.Assembly.GetExecutingAssembly().Location;
            return string.IsNullOrEmpty(p) ? Application.ExecutablePath : p;
        }
    }

    /// <summary>运行记录落盘（state.ini），GUI 与 --once 共用。</summary>
    internal static class StateStore
    {
        public static string Path()
        {
            try
            {
                return System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.ExecutablePath), "state.ini");
            }
            catch { return "state.ini"; }
        }

        public static void Save(RunResult r)
        {
            var sb = new StringBuilder();
            sb.AppendLine("time=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("success=" + r.Success);
            sb.AppendLine("error=" + r.Error);
            sb.AppendLine("best=" + r.BestIp);
            sb.AppendLine("score=" + r.BestScore.ToString("0"));
            sb.AppendLine("hosts=" + r.HostsIp);
            sb.AppendLine("candidates=" + r.Candidates);
            sb.AppendLine("r1=" + r.Round1Pass);
            sb.AppendLine("r2=" + r.Round2Pass);
            sb.AppendLine("publish=" + r.PublishState);
            foreach (var pr in r.Top)
                sb.AppendLine("row=" + pr.Cand.Ip + "\t" + pr.Cand.Country + "\t" + pr.ConnectMs.ToString("0") +
                              "\t" + pr.TlsMs.ToString("0") + "\t" + pr.TtfbMs.ToString("0") + "\t" + pr.Score.ToString("0"));
            File.WriteAllText(Path(), sb.ToString(), new UTF8Encoding(false));
        }
    }

    /// <summary>方案 1：hosts 把 github.com 指向 127.0.0.1，本地 443 反向代理转发到 gh.ifeng369.top。</summary>
    internal static class GitHubWebProxy
    {
        private static readonly object Sync = new object();
        private static readonly string[] KnownDomains = {
            "github.com",
            "www.github.com",
            "api.github.com",
            "codeload.github.com",
            "gist.github.com",
            "raw.githubusercontent.com",
            "objects.githubusercontent.com",
            "gist.githubusercontent.com",
            "avatars.githubusercontent.com",
            "camo.githubusercontent.com",
            "media.githubusercontent.com",
            "user-images.githubusercontent.com",
            "private-user-images.githubusercontent.com",
            "github.githubassets.com"
        };

        public static string[] Known { get { return (string[])KnownDomains.Clone(); } }

        /// <summary>配置里勾选的域名（githubProxyDomains，| 分隔）。空/缺省时全部启用。</summary>
        public static List<string> ActiveDomains(Config cfg)
        {
            var raw = cfg.List("githubProxyDomains", string.Join("|", KnownDomains));
            var list = new List<string>();
            foreach (var d in raw)
            {
                var t = (d ?? "").Trim().ToLowerInvariant();
                if (t.Length == 0) continue;
                if (!list.Contains(t)) list.Add(t);
            }
            return list;
        }

        public static bool Covers(Config cfg, string domain)
        {
            if (string.IsNullOrEmpty(domain)) return false;
            var d = domain.Trim().ToLowerInvariant();
            foreach (var x in ActiveDomains(cfg))
                if (string.Equals(x, d, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
        private static TcpListener _listener;
        private static TcpListener _proxyListener;
        private static Thread _accept;
        private static Thread _proxyAccept;
        private static bool _hostsMode;
        private static bool _sysProxySet;
        private static int _pacPort;
        private static X509Certificate2 _leaf;
        private static Config _cfg;
        private static Logger _log;
        private static volatile bool _running;

        public static bool IsRunning { get { return _running; } }

        // ---- 转发日志与流量统计（gh-proxy 界面读取） ----
        public static long TotalBytes;
        private static int _active;
        private static readonly System.Collections.Concurrent.ConcurrentQueue<string> _logQueue =
            new System.Collections.Concurrent.ConcurrentQueue<string>();

        public static int Active { get { return _active; } }

        public static string[] DrainLog(int max)
        {
            var list = new List<string>();
            string s;
            while (list.Count < max && _logQueue.TryDequeue(out s)) list.Add(s);
            return list.ToArray();
        }

        private static void Enqueue(string line)
        {
            while (_logQueue.Count > 1500) { string tmp; _logQueue.TryDequeue(out tmp); }
            _logQueue.Enqueue(DateTime.Now.ToString("HH:mm:ss") + " " + line);
        }

        private static string Upstream(Config cfg)
        {
            return cfg.Str("githubWebProxyUpstream", "https://gh.ifeng369.top").TrimEnd('/');
        }

        public static string Mode(Config cfg)
        {
            var m = (cfg.Str("githubWebProxyMode", "pac") ?? "").Trim().ToLowerInvariant();
            if (m != "hosts" && m != "both") m = "pac";
            return m;
        }

        public static int PacPort(Config cfg) { return cfg.Int("githubProxyPort", 8080); }

        public static string PacUrl(Config cfg) { return "http://127.0.0.1:" + PacPort(cfg) + "/proxy.pac"; }

        public static bool Start(Config cfg, Logger log)
        {
            lock (Sync)
            {
                if (_running) return true;
                _cfg = cfg;
                _log = log;
                try
                {
                    var root = EnsureRoot(log);
                    if (root == null) { log.Write("[webproxy] CA prepare failed, not enabled"); try { HostsManager.ApplyWebProxy(cfg, new List<string>(), log); } catch { } return false; }
                    _leaf = CreateLeaf(root);
                    int port = cfg.Int("githubWebProxyPort", 443);
                    _listener = new TcpListener(IPAddress.Loopback, port);
                    _listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                    _listener.Start(100);
                    _pacPort = PacPort(cfg);
                    _proxyListener = new TcpListener(IPAddress.Loopback, _pacPort);
                    _proxyListener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                    _proxyListener.Start(100);
                    _running = true;
                }
                catch (Exception ex)
                {
                    log.Write("[webproxy] 启动失败: " + ex.Message);
                    _running = false;
                    try { if (_listener != null) _listener.Stop(); } catch { }
                    try { if (_proxyListener != null) _proxyListener.Stop(); } catch { }
                    _listener = null;
                    _proxyListener = null;
                    try { HostsManager.ApplyWebProxy(cfg, new List<string>(), log); } catch { }
                    return false;
                }

                _hostsMode = Mode(cfg) != "pac";
                if (_hostsMode)
                {
                    var lines = new List<string>();
                    foreach (var d in ActiveDomains(cfg)) lines.Add("127.0.0.1 " + d);
                    var r = HostsManager.ApplyWebProxy(cfg, lines, log);
                    if (!r.Ok) log.Write("[webproxy] 写 hosts 失败: " + r.Message);
                }
                else
                {
                    try { HostsManager.ApplyWebProxy(cfg, new List<string>(), log); } catch { }
                }

                // 直连块里同一域名必须剔除，否则 DNS 会返回两条并可能先试到已失效的直连 IP
                try
                {
                    var ghLines = HostsManager.ReadGhLines();
                    var kept = new List<string>();
                    foreach (var gl in ghLines)
                    {
                        int sp = gl.IndexOf(' ');
                        if (sp <= 0) continue;
                        string gd = gl.Substring(sp + 1).Trim();
                        if (HostsManager.IsProxiedDomain(cfg, gd)) continue;
                        kept.Add(gl);
                    }
                    if (kept.Count != ghLines.Count)
                    {
                        var rg = HostsManager.ApplyGh(cfg, kept, log);
                        log.Write("[webproxy] 直连块已剔除被代理域名（保留 " + kept.Count + " 条）" + (rg.Ok ? "" : " 写入失败: " + rg.Message));
                    }
                }
                catch (Exception gex) { log.Write("[webproxy] 清理直连块失败: " + gex.Message); }

                _accept = new Thread(AcceptLoop);
                _accept.IsBackground = true;
                _accept.Name = "github-webproxy";
                _accept.Start();

                _proxyAccept = new Thread(ProxyLoop);
                _proxyAccept.IsBackground = true;
                _proxyAccept.Name = "github-proxy-connect";
                _proxyAccept.Start();

                if (!_hostsMode && cfg.Bool("githubWebProxySystemProxy", true))
                    _sysProxySet = SystemProxy.Enable(_pacPort, log);

                if (GitProxySetup.Enabled(cfg)) GitProxySetup.Enable(cfg, log);

                log.Write("[webproxy] 已启动 127.0.0.1:" + cfg.Int("githubWebProxyPort", 443) +
                          "（模式 " + Mode(cfg) + "，PAC " + PacUrl(cfg) + "）-> " + Upstream(cfg));
                return true;
            }
        }

        public static void Stop(Config cfg, Logger log)
        {
            lock (Sync)
            {
                if (!_running) return;
                _running = false;
                try { if (_listener != null) _listener.Stop(); } catch { }
                try { if (_proxyListener != null) _proxyListener.Stop(); } catch { }
                _listener = null;
                _proxyListener = null;
                try { if (_accept != null) _accept.Join(1500); } catch { }
                try { if (_proxyAccept != null) _proxyAccept.Join(1500); } catch { }
                _accept = null;
                _proxyAccept = null;
                try { HostsManager.ApplyWebProxy(cfg, new List<string>(), log); } catch { }
                if (_sysProxySet) { try { SystemProxy.Disable(log); } catch { } _sysProxySet = false; }
                try { GitProxySetup.Disable(log); } catch { }
                log.Write("[webproxy] 已停止，hosts 代理记录已移除");
            }
        }

        private static void AcceptLoop()
        {
            while (_running)
            {
                try
                {
                    var c = _listener.AcceptTcpClient();
                    Task.Factory.StartNew(delegate { Handle(c); });
                }
                catch
                {
                    if (!_running) break;
                    Thread.Sleep(200);
                }
            }
        }

        private static void ProxyLoop()
        {
            while (_running)
            {
                try
                {
                    var c = _proxyListener.AcceptTcpClient();
                    Task.Factory.StartNew(delegate { HandleProxy(c); });
                }
                catch
                {
                    if (!_running) break;
                    Thread.Sleep(200);
                }
            }
        }

        private static void HandleProxy(object state)
        {
            var client = (TcpClient)state;
            Interlocked.Increment(ref _active);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            string logMethod = "-", logHost = "-", logTarget = "-", logStatus = "-";
            long logBytes = 0;
            try
            {
                client.ReceiveTimeout = 120000;
                client.SendTimeout = 120000;
                using (client)
                {
                    var stream = client.GetStream();
                    var headBytes = ReadHeaders(stream, 65536);
                    if (headBytes == null || headBytes.Length == 0) return;
                    var text = Encoding.ASCII.GetString(headBytes);
                    int nl = text.IndexOf("\r\n");
                    var firstLine = nl > 0 ? text.Substring(0, nl) : text;
                    var parts = firstLine.Split(' ');
                    if (parts.Length < 2) return;
                    logMethod = parts[0];
                    logTarget = parts[1];

                    if (logMethod.Equals("GET", StringComparison.OrdinalIgnoreCase) &&
                        logTarget.IndexOf("/proxy.pac", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        logHost = "pac";
                        var body = Encoding.UTF8.GetBytes(PacText());
                        var head = "HTTP/1.1 200 OK\r\nContent-Type: application/x-ns-proxy-autoconfig\r\nContent-Length: " +
                                   body.Length + "\r\nConnection: close\r\n\r\n";
                        var hb = Encoding.ASCII.GetBytes(head);
                        stream.Write(hb, 0, hb.Length);
                        stream.Write(body, 0, body.Length);
                        stream.Flush();
                        logStatus = "200";
                        logBytes = body.Length;
                        return;
                    }

                    if (!logMethod.Equals("CONNECT", StringComparison.OrdinalIgnoreCase))
                    {
                        var bad = Encoding.ASCII.GetBytes("HTTP/1.1 400 Bad Request\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                        stream.Write(bad, 0, bad.Length);
                        stream.Flush();
                        logStatus = "400";
                        return;
                    }

                    var host = logTarget;
                    int port = 443;
                    int colon = host.LastIndexOf(':');
                    if (colon > 0)
                    {
                        int pp;
                        if (int.TryParse(host.Substring(colon + 1), out pp)) port = pp;
                        host = host.Substring(0, colon);
                    }
                    logHost = host;

                    var ok = Encoding.ASCII.GetBytes("HTTP/1.1 200 Connection established\r\n\r\n");
                    if (!Covers(_cfg, host))
                    {
                        stream.Write(ok, 0, ok.Length);
                        stream.Flush();
                        using (var up = new TcpClient())
                        {
                            up.Connect(host, port);
                            logStatus = "TUN";
                            Tunnel(stream, up.GetStream());
                        }
                        return;
                    }

                    stream.Write(ok, 0, ok.Length);
                    stream.Flush();
                    using (var ssl = new SslStream(stream, false))
                    {
                        ssl.AuthenticateAsServer(_leaf, false, SslProtocols.Tls12, false);
                        Forward(ssl, ref logStatus, ref logBytes, ref logMethod, ref logHost, ref logTarget);
                    }
                }
            }
            catch (Exception ex)
            {
                logStatus = "ERR";
                FailLog(ex, logHost, logTarget);
            }
            finally
            {
                Interlocked.Decrement(ref _active);
                sw.Stop();
                Report(logMethod, logHost, logTarget, logStatus, logBytes, sw);
            }
        }

        private static void FailLog(Exception ex, string logHost, string logTarget)
        {
            try
            {
                if (_log == null) return;
                var msg = new StringBuilder("[webproxy] 请求失败: " + ex.GetType().Name + ": " + ex.Message);
                for (var ie = ex.InnerException; ie != null; ie = ie.InnerException)
                {
                    msg.Append(" <- " + ie.GetType().Name + ": " + ie.Message);
                    var we = ie as System.ComponentModel.Win32Exception;
                    if (we != null) msg.Append(" (0x" + we.NativeErrorCode.ToString("X8") + ")");
                }
                msg.Append("  host=" + logHost + " target=" + logTarget);
                _log.Write(msg.ToString());
            }
            catch { }
        }

        private static void Report(string logMethod, string logHost, string logTarget, string logStatus, long logBytes, System.Diagnostics.Stopwatch sw)
        {
            double kb = logBytes / 1024.0;
            double secs = Math.Max(0.001, sw.Elapsed.TotalSeconds);
            Enqueue(logMethod + " " + logHost + logTarget + "  " + logStatus + "  " +
                    kb.ToString("0.#") + " KB  " + sw.ElapsedMilliseconds + " ms  " +
                    (kb / secs).ToString("0.#") + " KB/s");
        }

        private static void Forward(SslStream ssl, ref string logStatus, ref long logBytes, ref string logMethod, ref string logHost, ref string logTarget)
        {
            var headBytes = ReadHeaders(ssl, 65536);
            if (headBytes == null || headBytes.Length == 0) return;
            var head = Encoding.ASCII.GetString(headBytes);
            var lines = head.Split(new[] { "\r\n" }, StringSplitOptions.None);
            if (lines.Length == 0) return;
            var parts = lines[0].Split(' ');
            if (parts.Length < 3) return;
            var method = parts[0];
            var target = parts[1];

            var host = "github.com";
            var forward = new StringBuilder();
            int contentLen = 0;
            for (int i = 1; i < lines.Length; i++)
            {
                var ln = lines[i];
                if (ln.Length == 0) continue;
                int c = ln.IndexOf(':');
                if (c <= 0) continue;
                var name = ln.Substring(0, c).Trim();
                var val = ln.Substring(c + 1).Trim();
                if (name.Equals("Host", StringComparison.OrdinalIgnoreCase)) { host = val; continue; }
                if (name.Equals("Connection", StringComparison.OrdinalIgnoreCase)) continue;
                if (name.Equals("Proxy-Connection", StringComparison.OrdinalIgnoreCase)) continue;
                if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                {
                    int n;
                    if (int.TryParse(val, out n)) contentLen = n;
                }
                forward.Append(name).Append(": ").Append(val).Append("\r\n");
            }

            logMethod = method;
            logHost = host;
            logTarget = target;

            byte[] body = null;
            if (contentLen > 0)
            {
                body = new byte[contentLen];
                int read = 0;
                while (read < contentLen)
                {
                    int n = ssl.Read(body, read, contentLen - read);
                    if (n <= 0) break;
                    read += n;
                }
            }

            var upstream = Upstream(_cfg);
            var upHost = new Uri(upstream).Host;
            var upPath = "/https://" + host + (target.StartsWith("/") ? target : "/" + target);

            var sb = new StringBuilder();
            sb.Append(method).Append(' ').Append(upPath).Append(" HTTP/1.1\r\n");
            sb.Append("Host: ").Append(upHost).Append("\r\n");
            sb.Append(forward.ToString());
            sb.Append("Connection: close\r\n\r\n");

            using (var tcp = new TcpClient())
            {
                tcp.Connect(upHost, 443);
                tcp.ReceiveTimeout = 120000;
                tcp.SendTimeout = 120000;
                using (var ns = new SslStream(tcp.GetStream(), false))
                {
                    ns.AuthenticateAsClient(upHost);
                    var outHead = Encoding.ASCII.GetBytes(sb.ToString());
                    ns.Write(outHead, 0, outHead.Length);
                    if (body != null && body.Length > 0) ns.Write(body, 0, body.Length);
                    ns.Flush();

                    var resHeadBytes = ReadHeaders(ns, 65536);
                    if (resHeadBytes == null) return;
                    var resHeadText = Encoding.ASCII.GetString(resHeadBytes);
                    var stm = Regex.Match(resHeadText, "^HTTP/[\\d.]+\\s+(?<c>\\d{3})");
                    if (stm.Success) logStatus = stm.Groups["c"].Value;
                    var resOut = Encoding.ASCII.GetBytes(RewriteResponse(resHeadText, host));
                    ssl.Write(resOut, 0, resOut.Length);
                    ssl.Flush();

                    var buf = new byte[65536];
                    int n2;
                    while ((n2 = ns.Read(buf, 0, buf.Length)) > 0)
                    {
                        ssl.Write(buf, 0, n2);
                        ssl.Flush();
                        logBytes += n2;
                        Interlocked.Add(ref TotalBytes, n2);
                    }
                }
            }
        }

        private static void Tunnel(Stream a, Stream b)
        {
            var t = new Thread(delegate ()
            {
                try
                {
                    var buf = new byte[65536];
                    int n;
                    while ((n = a.Read(buf, 0, buf.Length)) > 0)
                    {
                        b.Write(buf, 0, n);
                        b.Flush();
                    }
                }
                catch { }
                finally { try { b.Close(); } catch { } }
            });
            t.IsBackground = true;
            t.Start();
            try
            {
                var buf2 = new byte[65536];
                int n2;
                while ((n2 = b.Read(buf2, 0, buf2.Length)) > 0)
                {
                    a.Write(buf2, 0, n2);
                    a.Flush();
                    Interlocked.Add(ref TotalBytes, n2);
                }
            }
            catch { }
            finally { try { a.Close(); } catch { } }
        }

        private static string PacText()
        {
            var sb = new StringBuilder();
            sb.AppendLine("function FindProxyForURL(url, host) {");
            sb.AppendLine("  var h = host.toLowerCase();");
            var active = ActiveDomains(_cfg);
            sb.Append("  var names = [");
            for (int i = 0; i < active.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append('"').Append(active[i]).Append('"');
            }
            sb.AppendLine("];");
            sb.AppendLine("  for (var i = 0; i < names.length; i++) {");
            sb.AppendLine("    if (h == names[i]) return \"PROXY 127.0.0.1:" + _pacPort + "; DIRECT\";");
            sb.AppendLine("  }");
            sb.AppendLine("  return \"DIRECT\";");
            sb.AppendLine("}");
            return sb.ToString();
        }

        private static void Handle(object state)
        {
            var client = (TcpClient)state;
            Interlocked.Increment(ref _active);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            string logMethod = "-", logHost = "-", logTarget = "-", logStatus = "-";
            long logBytes = 0;
            try
            {
                client.ReceiveTimeout = 120000;
                client.SendTimeout = 120000;
                using (client)
                using (var ssl = new SslStream(client.GetStream(), false))
                {
                    ssl.AuthenticateAsServer(_leaf, false, SslProtocols.Tls12, false);
                    var headBytes = ReadHeaders(ssl, 65536);
                    if (headBytes == null || headBytes.Length == 0) return;
                    var head = Encoding.ASCII.GetString(headBytes);
                    var lines = head.Split(new[] { "\r\n" }, StringSplitOptions.None);
                    if (lines.Length == 0) return;
                    var parts = lines[0].Split(' ');
                    if (parts.Length < 3) return;
                    var method = parts[0];
                    var target = parts[1];

                    var host = "github.com";
                    var forward = new StringBuilder();
                    int contentLen = 0;
                    for (int i = 1; i < lines.Length; i++)
                    {
                        var ln = lines[i];
                        if (ln.Length == 0) continue;
                        int c = ln.IndexOf(':');
                        if (c <= 0) continue;
                        var name = ln.Substring(0, c).Trim();
                        var val = ln.Substring(c + 1).Trim();
                        if (name.Equals("Host", StringComparison.OrdinalIgnoreCase)) { host = val; continue; }
                        if (name.Equals("Connection", StringComparison.OrdinalIgnoreCase)) continue;
                        if (name.Equals("Proxy-Connection", StringComparison.OrdinalIgnoreCase)) continue;
                        if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                        {
                            int n;
                            if (int.TryParse(val, out n)) contentLen = n;
                        }
                        forward.Append(name).Append(": ").Append(val).Append("\r\n");
                    }

                    logMethod = method;
                    logHost = host;
                    logTarget = target;

                    byte[] body = null;
                    if (contentLen > 0)
                    {
                        body = new byte[contentLen];
                        int read = 0;
                        while (read < contentLen)
                        {
                            int n = ssl.Read(body, read, contentLen - read);
                            if (n <= 0) break;
                            read += n;
                        }
                    }

                    var upstream = Upstream(_cfg);
                    var upHost = new Uri(upstream).Host;
                    var upPath = "/https://" + host + (target.StartsWith("/") ? target : "/" + target);

                    var sb = new StringBuilder();
                    sb.Append(method).Append(' ').Append(upPath).Append(" HTTP/1.1\r\n");
                    sb.Append("Host: ").Append(upHost).Append("\r\n");
                    sb.Append(forward.ToString());
                    sb.Append("Connection: close\r\n\r\n");

                    for (int attempt = 0; attempt < 3; attempt++)
                    {
                    using (var tcp = new TcpClient())
                    {
                        tcp.Connect(upHost, 443);
                        tcp.ReceiveTimeout = 120000;
                        tcp.SendTimeout = 120000;
                        using (var ns = new SslStream(tcp.GetStream(), false))
                        {
                            ns.AuthenticateAsClient(upHost);
                            var outHead = Encoding.ASCII.GetBytes(sb.ToString());
                            ns.Write(outHead, 0, outHead.Length);
                            if (body != null && body.Length > 0) ns.Write(body, 0, body.Length);
                            ns.Flush();

                            var resHeadBytes = ReadHeaders(ns, 65536);
                            if (resHeadBytes == null) return;
                            var resHeadText = Encoding.ASCII.GetString(resHeadBytes);
                            var stm = Regex.Match(resHeadText, "^HTTP/[\\d.]+\\s+(?<c>\\d{3})");
                            if (stm.Success) logStatus = stm.Groups["c"].Value;
                            if (stm.Success && attempt < 2 &&
                                (logStatus == "403" || logStatus == "429" || logStatus == "502" || logStatus == "503"))
                            {
                                _log.Write("[webproxy] 上游 " + logStatus + "，重试第 " + (attempt + 2) + " 次: " + logHost + logTarget);
                                Thread.Sleep(600);
                                continue;
                            }
                            if (logStatus == "403")
                            {
                                var dbg = sb.ToString().Replace("\r\n", " | ");
                                if (dbg.Length > 700) dbg = dbg.Substring(0, 700);
                                _log.Write("[webproxy][dbg] 403 上游请求头: " + dbg);
                            }
                            var resOut = Encoding.ASCII.GetBytes(RewriteResponse(resHeadText, host));
                            ssl.Write(resOut, 0, resOut.Length);
                            ssl.Flush();

                            var buf = new byte[65536];
                            int n2;
                            while ((n2 = ns.Read(buf, 0, buf.Length)) > 0)
                            {
                                ssl.Write(buf, 0, n2);
                                ssl.Flush();
                                logBytes += n2;
                                Interlocked.Add(ref TotalBytes, n2);
                            }
                        }
                    }
                    break;
                    }
                }
            }
            catch (Exception ex)
            {
                logStatus = "ERR";
                try
                {
                    if (_log != null)
                    {
                        var msg = new StringBuilder("[webproxy] 请求失败: " + ex.GetType().Name + ": " + ex.Message);
                        for (var ie = ex.InnerException; ie != null; ie = ie.InnerException)
                        {
                            msg.Append(" <- " + ie.GetType().Name + ": " + ie.Message);
                            var we = ie as System.ComponentModel.Win32Exception;
                            if (we != null) msg.Append(" (0x" + we.NativeErrorCode.ToString("X8") + ")");
                        }
                        msg.Append("  host=" + logHost + " target=" + logTarget);
                        _log.Write(msg.ToString());
                    }
                }
                catch { }
            }
            finally
            {
                Interlocked.Decrement(ref _active);
                sw.Stop();
                double kb = logBytes / 1024.0;
                double secs = Math.Max(0.001, sw.Elapsed.TotalSeconds);
                Enqueue(logMethod + " " + logHost + logTarget + "  " + logStatus + "  " +
                        kb.ToString("0.#") + " KB  " + sw.ElapsedMilliseconds + " ms  " +
                        (kb / secs).ToString("0.#") + " KB/s");
            }
        }

        private static byte[] ReadHeaders(Stream s, int max)
        {
            var ms = new MemoryStream();
            int st = 0;
            while (ms.Length < max)
            {
                int b = s.ReadByte();
                if (b < 0) break;
                ms.WriteByte((byte)b);
                if (b == '\r' && (st == 0 || st == 2)) st++;
                else if (b == '\n' && (st == 1 || st == 3))
                {
                    st++;
                    if (st == 4) break;
                }
                else st = 0;
            }
            return ms.Length == 0 ? null : ms.ToArray();
        }

        private static string RewriteResponse(string head, string host)
        {
            var lines = head.Split(new[] { "\r\n" }, StringSplitOptions.None);
            var sb = new StringBuilder();
            for (int i = 0; i < lines.Length; i++)
            {
                var ln = lines[i];
                if (ln.Length == 0) continue;
                int c = ln.IndexOf(':');
                if (c > 0)
                {
                    var name = ln.Substring(0, c);
                    var val = ln.Substring(c + 1).Trim();
                    if (name.Equals("Location", StringComparison.OrdinalIgnoreCase))
                    {
                        if (val.StartsWith("/https://") || val.StartsWith("/http://")) val = val.Substring(1);
                        else if (val.StartsWith("/") && !val.StartsWith("//")) val = "https://" + host + val;
                        ln = name + ": " + val;
                    }
                    else if (name.Equals("Connection", StringComparison.OrdinalIgnoreCase) ||
                             name.Equals("Keep-Alive", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                }
                sb.Append(ln).Append("\r\n");
            }
            sb.Append("Connection: close\r\n\r\n");
            return sb.ToString();
        }

        private static string CaPath()
        {
            var dir = Path.GetDirectoryName(Application.ExecutablePath);
            return Path.Combine(dir, "gh-proxy-ca.pfx");
        }

        private static X509Certificate2 EnsureRoot(Logger log)
        {
            var pfx = CaPath();
            X509Certificate2 root = null;
            try
            {
                if (File.Exists(pfx)) root = new X509Certificate2(pfx, "ghproxy", X509KeyStorageFlags.Exportable);
            }
            catch (Exception ex) { log.Write("[webproxy] 读取根证书失败: " + ex.Message); }

            if (root == null)
            {
                using (var rsa = RSA.Create(2048))
                {
                    var req = new CertificateRequest("CN=gh-proxy local root", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                    req.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
                    req.CertificateExtensions.Add(new X509KeyUsageExtension(
                        X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign | X509KeyUsageFlags.DigitalSignature, true));
                    req.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(req.PublicKey, false));
                    root = req.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddYears(10));
                }
                File.WriteAllBytes(pfx, root.Export(X509ContentType.Pfx, "ghproxy"));
                log.Write("[webproxy] 已生成本地根证书 " + pfx);
            }

            try
            {
                var pub = new X509Certificate2(root.Export(X509ContentType.Cert));
                var store = new X509Store(StoreName.Root, StoreLocation.LocalMachine);
                store.Open(OpenFlags.ReadWrite);
                if (store.Certificates.Find(X509FindType.FindByThumbprint, pub.Thumbprint, false).Count == 0)
                {
                    store.Add(pub);
                    log.Write("[webproxy] 本地根证书已装入「受信任的根证书颁发机构」");
                }
                store.Close();
            }
            catch (Exception ex)
            {
                log.Write("[webproxy] 安装根证书失败（需管理员）: " + ex.Message);
                return null;
            }

            return root;
        }

        private static X509Certificate2 CreateLeaf(X509Certificate2 root)
        {
            using (var rsa = RSA.Create(2048))
            {
                var req = new CertificateRequest("CN=github.com", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                var san = new SubjectAlternativeNameBuilder();
                foreach (var d in KnownDomains) san.AddDnsName(d);
                san.AddDnsName("*.githubusercontent.com");
                san.AddDnsName("*.githubassets.com");
                req.CertificateExtensions.Add(san.Build());
                req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
                req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
                    new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, false));
                req.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(req.PublicKey, false));

                var rootKey = root.GetRSAPrivateKey();
                var sig = X509SignatureGenerator.CreateForRSA(rootKey, RSASignaturePadding.Pkcs1);
                var serial = new byte[8];
                using (var rng = new RNGCryptoServiceProvider()) rng.GetBytes(serial);
                var cert = req.Create(root.SubjectName, sig, DateTimeOffset.Now.AddDays(-1),
                                      DateTimeOffset.Now.AddYears(3), serial);
                var withKey = cert.CopyWithPrivateKey(rsa);
                // 必须经 PFX 再导入一次，否则 SChannel 认不到临时私钥（握手报「安全通道没有可用的凭据」）
                return new X509Certificate2(withKey.Export(X509ContentType.Pfx, "ghproxy"), "ghproxy",
                                            X509KeyStorageFlags.MachineKeySet | X509KeyStorageFlags.Exportable);
            }
        }
    }

    /// <summary>Windows 系统代理（PAC）：写 HKCU Internet Settings 的 AutoConfigURL。</summary>
    internal static class SystemProxy
    {
        private const string RegPath = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
        private const int INTERNET_OPTION_SETTINGS_CHANGED = 39;
        private const int INTERNET_OPTION_REFRESH = 37;

        [System.Runtime.InteropServices.DllImport("wininet.dll", SetLastError = true)]
        private static extern bool InternetSetOption(IntPtr hInternet, int dwOption, IntPtr lpBuffer, int dwBufferLength);

        private static void Notify()
        {
            try
            {
                InternetSetOption(IntPtr.Zero, INTERNET_OPTION_SETTINGS_CHANGED, IntPtr.Zero, 0);
                InternetSetOption(IntPtr.Zero, INTERNET_OPTION_REFRESH, IntPtr.Zero, 0);
            }
            catch { }
        }

        public static string Current()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RegPath, false))
                {
                    if (k == null) return "";
                    var v = k.GetValue("AutoConfigURL") as string;
                    return v ?? "";
                }
            }
            catch { return ""; }
        }

        public static bool IsPacUrl(string url)
        {
            return url.Length > 0 && string.Equals(Current(), url, StringComparison.OrdinalIgnoreCase);
        }

        public static bool Enable(int pacPort, Logger log)
        {
            try
            {
                var url = "http://127.0.0.1:" + pacPort + "/proxy.pac";
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RegPath, true))
                {
                    if (k == null) return false;
                    k.SetValue("AutoConfigURL", url, Microsoft.Win32.RegistryValueKind.String);
                    k.SetValue("ProxyEnable", 0, Microsoft.Win32.RegistryValueKind.DWord);
                }
                Notify();
                log.Write("[webproxy] 系统代理已指向 PAC " + url);
                return true;
            }
            catch (Exception ex)
            {
                log.Write("[webproxy] 设置系统代理失败: " + ex.Message);
                return false;
            }
        }

        public static void Disable(Logger log)
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RegPath, true))
                {
                    if (k != null) k.DeleteValue("AutoConfigURL", false);
                }
                Notify();
                log.Write("[webproxy] 系统代理已取消（AutoConfigURL 已删除）");
            }
            catch (Exception ex)
            {
                log.Write("[webproxy] 取消系统代理失败: " + ex.Message);
            }
        }
    }

    internal static class GitProxySetup
    {
        private static readonly string[] Keys = new string[]
        {
            "http.https://github.com.proxy",
            "http.sslBackend",
            "http.schannelCheckRevoke"
        };

        private static string UndoPath()
        {
            try { return Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "git-proxy-undo.ini"); }
            catch { return "git-proxy-undo.ini"; }
        }

        private static string Run(string args)
        {
            try
            {
                var psi = new ProcessStartInfo("git", args);
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.CreateNoWindow = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                using (var p = Process.Start(psi))
                {
                    string o = p.StandardOutput.ReadToEnd();
                    p.StandardError.ReadToEnd();
                    p.WaitForExit(4000);
                    return o.Trim();
                }
            }
            catch { return null; }
        }

        private static string Get(string key)
        {
            var s = Run("config --global --get-all \"" + key + "\"");
            return s == null ? null : s;
        }

        private static void Set(string key, string value)
        {
            Run("config --global --replace-all \"" + key + "\" \"" + value + "\"");
        }

        private static void Unset(string key)
        {
            Run("config --global --unset-all \"" + key + "\"");
        }

        public static bool Enabled(Config cfg)
        {
            return cfg.Bool("githubGitProxy", true);
        }

        public static void Enable(Config cfg, Logger log)
        {
            try
            {
                var proxyUrl = "http://127.0.0.1:" + cfg.Int("githubProxyPort", 8080);
                var undo = UndoPath();

                if (!File.Exists(undo))
                {
                    var sb = new StringBuilder();
                    foreach (var k in Keys)
                    {
                        var v = Get(k);
                        sb.Append(k).Append('\t').Append(v == null || v.Length == 0 ? "\u0001" : v).Append("\r\n");
                    }
                    File.WriteAllText(undo, sb.ToString(), new UTF8Encoding(false));
                }

                Set("http.https://github.com.proxy", proxyUrl);
                Set("http.sslBackend", "schannel");
                Set("http.schannelCheckRevoke", "false");
                log.Write("[git] 已设置 git 走本地代理 " + proxyUrl + "（sslBackend=schannel，关闭吊销检查）");
            }
            catch (Exception ex)
            {
                log.Write("[git] 设置 git 代理失败: " + ex.Message);
            }
        }

        public static void Disable(Logger log)
        {
            try
            {
                var undo = UndoPath();
                if (!File.Exists(undo)) return;
                var lines = File.ReadAllLines(undo, Encoding.UTF8);
                foreach (var line in lines)
                {
                    if (line.Length == 0) continue;
                    var parts = line.Split('\t');
                    if (parts.Length < 2) continue;
                    var key = parts[0];
                    var val = parts[1];
                    if (val == "\u0001")
                    {
                        Unset(key);
                        continue;
                    }
                    // 不把指向本机已停止的 socks 代理恢复回去
                    if (key.EndsWith(".proxy", StringComparison.OrdinalIgnoreCase) &&
                        val.StartsWith("socks", StringComparison.OrdinalIgnoreCase) &&
                        (val.IndexOf("127.0.0.1", StringComparison.Ordinal) >= 0 || val.IndexOf("localhost", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        Unset(key);
                        continue;
                    }
                    Set(key, val);
                }
                File.Delete(undo);
                log.Write("[git] 已恢复原有 git 代理配置");
            }
            catch (Exception ex)
            {
                log.Write("[git] 恢复 git 配置失败: " + ex.Message);
            }
        }
    }

    internal class MainForm : Form
    {        private readonly Config _cfg;
        private readonly Logger _log;
        private readonly Label _lblState = new Label();
        private readonly Label _lblNext = new Label();
        private readonly Label _lblIp = new Label();
        private readonly Label _lblInfo = new Label();
        private readonly TextBox _txtLog = new TextBox();
        private readonly DataGridView _grid = new DataGridView();
        private readonly Button _btnRun = new Button();
        private readonly Button _btnProbe = new Button();
        private readonly Button _btnGhHosts = new Button();
        private readonly Button _btnConfig = new Button();
        private readonly Button _btnLogs = new Button();
        private readonly Button _btnHosts = new Button();
        private readonly CheckBox _chkStartup = new CheckBox();
        private readonly System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer();
        private readonly NotifyIcon _tray = new NotifyIcon();
        private DateTime _nextRun = DateTime.MinValue;
        private bool _busy;
        private bool _reallyExit;

        public MainForm(Config cfg, Logger log)
        {
            _cfg = cfg;
            _log = log;
            Text = "Cloudflare IP 优选客户端";
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96F, 96F);
            Width = 1240;
            Height = 800;
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            Font = new Font("Microsoft YaHei UI", 9f);
            Icon = AppIcon.Load();

            var top = new Panel { Dock = DockStyle.Top, Height = 96, Padding = new Padding(12, 10, 12, 6) };
            _lblState.Text = "状态: 待运行";
            _lblState.Font = new Font(Font.FontFamily, 10f, FontStyle.Bold);
            _lblState.AutoSize = true;
            _lblState.Location = new Point(12, 10);
            _lblNext.AutoSize = true;
            _lblNext.Location = new Point(12, 34);
            _lblIp.AutoSize = true;
            _lblIp.Location = new Point(12, 56);
            _lblInfo.AutoSize = true;
            _lblInfo.ForeColor = Color.DimGray;
            _lblInfo.Location = new Point(320, 34);
            top.Controls.Add(_lblState);
            top.Controls.Add(_lblNext);
            top.Controls.Add(_lblIp);
            top.Controls.Add(_lblInfo);

            var topRight = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                Width = 152,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false,
                Padding = new Padding(0, 4, 0, 0)
            };
            _btnGhHosts.Text = "GitHub 代理";
            _btnGhHosts.Size = new Size(140, 32);
            _btnGhHosts.Margin = new Padding(0);
            _btnGhHosts.Click += BtnGhHostsClick;
            topRight.Controls.Add(_btnGhHosts);
            top.Controls.Add(topRight);

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 230, Padding = new Padding(12, 6, 12, 10) };

            var bars = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 42,
                WrapContents = false,
                AutoSize = false,
                Padding = new Padding(0)
            };

            _btnRun.Text = "立即检测并发布";
            _btnRun.Size = new Size(140, 32);
            _btnRun.Margin = new Padding(0, 0, 8, 0);
            _btnProbe.Text = "只检测不发布";
            _btnProbe.Size = new Size(120, 32);
            _btnProbe.Margin = new Padding(0, 0, 8, 0);
            _btnConfig.Text = "打开配置";
            _btnConfig.Size = new Size(90, 32);
            _btnConfig.Margin = new Padding(0, 0, 8, 0);
            _btnLogs.Text = "打开日志";
            _btnLogs.Size = new Size(90, 32);
            _btnLogs.Margin = new Padding(0, 0, 8, 0);
            _btnHosts.Text = "打开 hosts";
            _btnHosts.Size = new Size(96, 32);
            _btnHosts.Margin = new Padding(0, 0, 8, 0);

            _chkStartup.Text = "开机启动";
            _chkStartup.AutoSize = true;
            _chkStartup.Margin = new Padding(4, 9, 0, 0);
            _chkStartup.Checked = StartupManager.IsEnabled();
            _chkStartup.Click += BtnStartupClick;

            _btnRun.Click += BtnRunClick;
            _btnProbe.Click += BtnProbeClick;
            _btnConfig.Click += delegate { Process.Start("notepad.exe", _cfg.Path); };
            _btnLogs.Click += delegate { Process.Start("explorer.exe", Path.GetDirectoryName(_logPath())); };
            _btnHosts.Click += delegate { Process.Start("notepad.exe", HostsManager.HostsPath); };

            bars.Controls.Add(_btnRun);
            bars.Controls.Add(_btnProbe);
            bars.Controls.Add(_btnConfig);
            bars.Controls.Add(_btnLogs);
            bars.Controls.Add(_btnHosts);
            bars.Controls.Add(_chkStartup);

            _txtLog.Multiline = true;
            _txtLog.ScrollBars = ScrollBars.Vertical;
            _txtLog.ReadOnly = true;
            _txtLog.Dock = DockStyle.Fill;
            _txtLog.BackColor = Color.FromArgb(250, 250, 250);
            _txtLog.Font = new Font("Consolas", 9f);
            _txtLog.BorderStyle = BorderStyle.FixedSingle;

            bottom.Controls.Add(_txtLog);
            bottom.Controls.Add(bars);

            _grid.Dock = DockStyle.Fill;
            _grid.ReadOnly = true;
            _grid.AllowUserToAddRows = false;
            _grid.RowHeadersVisible = false;
            _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            _grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
            _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            _grid.BackgroundColor = Color.White;
            _grid.BorderStyle = BorderStyle.None;
            _grid.Columns.Add("idx", "序号");
            _grid.Columns.Add("ip", "IP");
            _grid.Columns.Add("cc", "国家");
            _grid.Columns.Add("conn", "连接 ms");
            _grid.Columns.Add("tls", "TLS ms");
            _grid.Columns.Add("ttfb", "TTFB ms");
            _grid.Columns.Add("score", "分数");
            _grid.Columns["idx"].FillWeight = 6;
            _grid.Columns["ip"].FillWeight = 30;
            _grid.Columns["cc"].FillWeight = 9;
            _grid.Columns["conn"].FillWeight = 14;
            _grid.Columns["tls"].FillWeight = 13;
            _grid.Columns["ttfb"].FillWeight = 14;
            _grid.Columns["score"].FillWeight = 11;
            _grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(248, 249, 251);
            foreach (DataGridViewColumn col in _grid.Columns)
            {
                col.SortMode = DataGridViewColumnSortMode.NotSortable;
                col.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleLeft;
            }
            _grid.ColumnHeadersDefaultCellStyle.Padding = new Padding(6, 0, 6, 0);

            Controls.Add(_grid);
            Controls.Add(top);
            Controls.Add(bottom);

            _log.Line += delegate(string s)
            {
                if (IsDisposed) return;
                if (InvokeRequired) { try { BeginInvoke(new Action<string>(AppendLog), s); } catch { } }
                else AppendLog(s);
            };

            _timer.Interval = 1000;
            _timer.Tick += TimerTick;
            _timer.Start();


            BuildTray();

            FormClosing += OnFormClosing;
            FormClosed += delegate { _tray.Visible = false; _tray.Dispose(); };

            Load += delegate
            {
                FitGridColumns();
                LoadState();
                ScheduleNext();
                if (_cfg.Bool("startMinimized", false))
                {
                    WindowState = FormWindowState.Minimized;
                    Hide();
                }
                if (_cfg.Bool("runOnStart", false)) BeginInvoke(new Action(delegate { RunCycle(true); }));
            };
        }

        private void FitGridColumns()
        {
            try
            {
                _grid.RowTemplate.Height = _grid.Font.Height + 12;
                _grid.ColumnHeadersDefaultCellStyle.Font = new Font(_grid.Font.FontFamily, _grid.Font.Size, FontStyle.Bold);
                using (var g = _grid.CreateGraphics())
                {
                    foreach (DataGridViewColumn col in _grid.Columns)
                    {
                        var font = _grid.ColumnHeadersDefaultCellStyle.Font;
                        // 按当前 DPI 实测列头文字宽度，留出 padding，保证不截断
                        var measured = TextRenderer.MeasureText(g, col.HeaderText + "00", font,
                            new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding);
                        col.MinimumWidth = measured.Width + 26;
                    }
                }
            }
            catch { }
        }

        private void BuildTray()
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("显示主界面", null, delegate { ShowMain(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("立即检测并发布", null, delegate { RunCycle(true); });
            menu.Items.Add("只检测不发布", null, delegate { RunCycle(false); });
            menu.Items.Add("打开日志目录", null, delegate { Process.Start("explorer.exe", Path.GetDirectoryName(_logPath())); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出", null, delegate { ExitApp(); });

            _tray.Icon = new Icon(AppIcon.Load(), SystemInformation.SmallIconSize);
            _tray.Text = "Cloudflare IP 优选客户端";
            _tray.ContextMenuStrip = menu;
            _tray.Visible = true;
            _tray.DoubleClick += delegate { ShowMain(); };
            _tray.BalloonTipClicked += delegate { ShowMain(); };
        }

        private void ShowBalloon(string title, string text, ToolTipIcon icon)
        {
            try
            {
                _tray.BalloonTipTitle = title;
                _tray.BalloonTipText = text;
                _tray.BalloonTipIcon = icon;
                _tray.ShowBalloonTip(4000);
            }
            catch { }
        }

        private void ShowMain()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
            BringToFront();
        }

        private void ExitApp()
        {
            _reallyExit = true;
            _tray.Visible = false;
            Close();
            Application.Exit();
        }

        private void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            if (_reallyExit)
            {
                return;
            }
            // 点 X 不退出，收进托盘继续按小时运行
            e.Cancel = true;
            Hide();
        }

        private static string _logPath()
        {
            return Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "logs", "cfip-" + DateTime.Now.ToString("yyyyMMdd") + ".log");
        }

        private void AppendLog(string s)
        {
            _txtLog.AppendText(s + "\r\n");
            if (_txtLog.Lines.Length > 1200)
            {
                var keep = _txtLog.Lines.Skip(_txtLog.Lines.Length - 800).ToArray();
                _txtLog.Lines = keep;
            }
        }

        private void ScheduleNext() { ScheduleNext(DateTime.Now); }

        private void ScheduleNext(DateTime from)
        {
            _nextRun = from.AddMinutes(Math.Max(1, _cfg.Int("intervalMinutes", 60)));
            UpdateNextLabel();
        }

        private void UpdateNextLabel()
        {
            var left = _nextRun - DateTime.Now;
            if (left < TimeSpan.Zero) left = TimeSpan.Zero;
            _lblNext.Text = "下次运行: " + _nextRun.ToString("HH:mm:ss") + "（还有 " + ((int)left.TotalMinutes).ToString("00") + " 分 " + left.Seconds.ToString("00") + " 秒）";
        }

        private void TimerTick(object sender, EventArgs e)
        {
            UpdateNextLabel();
            if (!_busy && DateTime.Now >= _nextRun) RunCycle(true);
        }

        private void BtnRunClick(object sender, EventArgs e) { RunCycle(true); }
        private void BtnProbeClick(object sender, EventArgs e) { RunCycle(false); }
        private void BtnStartupClick(object sender, EventArgs e)
        {
            bool want = _chkStartup.Checked;
            try
            {
                StartupManager.Set(want);
                _chkStartup.Checked = StartupManager.IsEnabled();
                _log.Write("[startup] 开机启动已" + (_chkStartup.Checked ? "开启" : "关闭") +
                           (_chkStartup.Checked ? "（登录时会弹一次 UAC）" : ""));
            }
            catch (Exception ex)
            {
                _chkStartup.Checked = !want;
                MessageBox.Show(this, "设置开机启动失败：" + ex.Message, "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void BtnGhHostsClick(object sender, EventArgs e)
        {
            try
            {
                var exe = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "gh-proxy.exe");
                if (!File.Exists(exe))
                {
                    MessageBox.Show(this, "未找到 gh-proxy.exe（应与本程序放在同一目录）。", "GitHub 代理",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                Process.Start(exe, "--from-cfip");
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "GitHub 代理", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void RunCycle(bool publish)
        {
            if (_busy) return;
            _busy = true;
            // 手动或定时触发后，下一次定时都从本次开始时间重新计算
            ScheduleNext(DateTime.Now);
            _btnRun.Enabled = false;
            _btnProbe.Enabled = false;
            _lblState.Text = "状态: 检测中…";
            _grid.Rows.Clear();

            var onEach = new Action<ProbeResult>(delegate(ProbeResult pr)
            {
                // 不在 UI 线程做重活，这里只记录；表格在结束后刷新
            });

            Task.Run(async () =>
            {
                var result = await Pipeline.Run(_cfg, _log, publish, _cfg.Bool("hostsEnabled", true), onEach);


                try
                {
                    if (!IsDisposed) BeginInvoke(new Action(delegate { ApplyResult(result); }));
                }
                catch { }
            });
        }

        private static string StatePath()
        {
            return Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "state.ini");
        }

        /// <summary>把本轮结果落盘，下次启动直接显示上次记录，不用重跑。</summary>
        private void SaveState(RunResult r)
        {
            try { StateStore.Save(r); }
            catch (Exception ex) { _log.Write("[warn] 保存运行记录失败: " + ex.Message); }
        }

        private void LoadState()
        {
            try
            {
                if (!File.Exists(StatePath())) return;
                var kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var rows = new List<string[]>();
                foreach (var line in File.ReadAllLines(StatePath()))
                {
                    if (line.Length == 0) continue;
                    if (line.StartsWith("row=", StringComparison.Ordinal))
                    {
                        var p = line.Substring(4).Split('\t');
                        if (p.Length == 6) rows.Add(p);
                        continue;
                    }
                    int eq = line.IndexOf('=');
                    if (eq > 0) kv[line.Substring(0, eq)] = line.Substring(eq + 1);
                }
                if (kv.Count == 0) return;

                _grid.Rows.Clear();
                int i = 1;
                foreach (var p in rows) _grid.Rows.Add(i++, p[0], p[1], p[2], p[3], p[4], p[5]);

                string bestIp, bestScore, hostsIp, cand, r1, r2, pub, when, okStr, errStr;
                kv.TryGetValue("best", out bestIp);
                kv.TryGetValue("score", out bestScore);
                kv.TryGetValue("hosts", out hostsIp);
                _lblIp.Text = "上次最优: " + (!string.IsNullOrEmpty(bestIp) ? bestIp + "（分数 " + (bestScore ?? "") + "）" : "-") +
                              "    hosts: " + (string.IsNullOrEmpty(hostsIp) ? "-" : hostsIp);
                kv.TryGetValue("candidates", out cand);
                kv.TryGetValue("r1", out r1);
                kv.TryGetValue("r2", out r2);
                kv.TryGetValue("publish", out pub);
                _lblInfo.Text = "上次: 候选 " + (cand ?? "0") + " / 一轮 " + (r1 ?? "0") + " / 二轮 " + (r2 ?? "0") + " / 发布 " + (pub ?? "-");

                kv.TryGetValue("time", out when);
                kv.TryGetValue("success", out okStr);
                kv.TryGetValue("error", out errStr);
                bool ok = string.Equals(okStr, "True", StringComparison.OrdinalIgnoreCase);
                _lblState.Text = "状态: 就绪（上次 " + (when ?? "") + (ok ? " 正常" : " 失败") + "）";
                _lblState.ForeColor = ok ? Color.FromArgb(20, 130, 60) : Color.Firebrick;
                _log.Write("=== 已载入上次运行记录（" + (when ?? "") + "）" + (ok ? "" : "：" + (errStr ?? "")) + " ===");
            }
            catch (Exception ex) { _log.Write("[warn] 载入运行记录失败: " + ex.Message); }
        }

        private void ApplyResult(RunResult r)
        {
            _busy = false;
            _btnRun.Enabled = true;
            _btnProbe.Enabled = true;
            _grid.Rows.Clear();
            int i = 1;
            foreach (var pr in r.Top)
            {
                _grid.Rows.Add(i++, pr.Cand.Ip, pr.Cand.Country,
                    pr.ConnectMs.ToString("0"), pr.TlsMs.ToString("0"), pr.TtfbMs.ToString("0"), pr.Score.ToString("0"));
            }
            _lblState.Text = r.Success ? "状态: 正常" : "状态: 失败 - " + r.Error;
            _lblState.ForeColor = r.Success ? Color.FromArgb(20, 130, 60) : Color.Firebrick;
            _lblIp.Text = "当前最优: " + (r.BestIp.Length > 0 ? r.BestIp + "（TLS " + r.BestScore.ToString("0") + " ms）" : "-") +
                          "    hosts: " + (r.HostsIp.Length > 0 ? r.HostsIp : "-");
            _lblInfo.Text = "候选 " + r.Candidates + " / 一轮 " + r.Round1Pass + " / 二轮 " + r.Round2Pass +
                            " / 发布 " + (r.PublishState.Length > 0 ? r.PublishState : "-");
            UpdateNextLabel();
            SaveState(r);

            if (!Visible)
            {
                if (r.Success)
                {
                    var pub = r.PublishState == "pushed" ? "已推送" : (r.PublishState == "unchanged" ? "列表未变" : r.PublishState);
                    ShowBalloon("检测完成", r.BestIp + " 可用 " + r.Top.Count + " 个，" + pub + "；下次 " + _nextRun.ToString("HH:mm"), ToolTipIcon.Info);
                }
                else
                {
                    ShowBalloon("检测失败", r.Error, ToolTipIcon.Warning);
                }
            }
        }
    }

    internal static class Program
    {
        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int processId);
        [DllImport("kernel32.dll")]
        private static extern bool AllocConsole();

        [STAThread]
        private static int Main(string[] args)
        {
            var dir = Path.GetDirectoryName(Application.ExecutablePath);
            var cfgPath = Path.Combine(dir, "config.ini");
            var cfg = File.Exists(cfgPath) ? Config.Load(cfgPath) : Config.CreateDefault(cfgPath);
            var logDir = Path.Combine(dir, "logs");
            Logger.Prune(logDir, cfg.Int("logKeepDays", 14));
            var log = new Logger(Path.Combine(logDir, "cfip-" + DateTime.Now.ToString("yyyyMMdd") + ".log"));

            var once = args.Any(a => string.Equals(a, "--once", StringComparison.OrdinalIgnoreCase));
            var dry = args.Any(a => string.Equals(a, "--dry-run", StringComparison.OrdinalIgnoreCase));
            var noHosts = args.Any(a => string.Equals(a, "--no-hosts", StringComparison.OrdinalIgnoreCase));
            var ghOnly = args.Any(a => string.Equals(a, "--gh", StringComparison.OrdinalIgnoreCase));

            // 探测是阻塞式 TLS 握手，并发 = 线程数；不抬高线程池下限会被限流成“假超时”
            int conc = Math.Max(32, cfg.Int("concurrency", 32));
            int minThreads, minIo;
            ThreadPool.GetMinThreads(out minThreads, out minIo);
            ThreadPool.SetMinThreads(Math.Max(minThreads, conc + 32), Math.Max(minIo, conc + 32));
            ServicePointManager.DefaultConnectionLimit = Math.Max(ServicePointManager.DefaultConnectionLimit, conc + 16);

            if (ghOnly)
            {
                AttachConsole(-1);
                var g = GitHubHosts.Run(cfg, log);
                Console.WriteLine("");
                Console.WriteLine("[gh] ok=" + g.Ok + " domains=" + g.Map.Count + "/" + g.Domains +
                                  " changed=" + g.HostsChanged + " msg=" + g.Message);
                foreach (var kv in g.Map) Console.WriteLine("  " + kv.Value + " " + kv.Key);
                if (!g.Ok) Console.WriteLine("[error] " + g.Error);
                return g.Ok ? 0 : 2;
            }

            if (once || dry)
            {
                AttachConsole(-1);
                var exit = 1;
                try
                {
                    var r = Pipeline.Run(cfg, log, !dry, !dry && !noHosts, null).GetAwaiter().GetResult();
                    if (!dry) { try { StateStore.Save(r); } catch { } }
                    Console.WriteLine("");
                    Console.WriteLine("[result] success=" + r.Success + " candidates=" + r.Candidates + " r1=" + r.Round1Pass +
                                      " r2=" + r.Round2Pass + " publish=" + r.PublishState + " best=" + r.BestIp +
                                      " score=" + r.BestScore.ToString("0") + " hosts=" + (r.HostsChanged ? r.HostsIp : "unchanged"));
                    if (!r.Success) Console.WriteLine("[error] " + r.Error);
                    exit = r.Success ? 0 : 2;
                }
                catch (Exception ex)
                {
                    Console.WriteLine("[fatal] " + ex.Message);
                    exit = 3;
                }
                return exit;
            }

            bool created;
            using (var mutex = new Mutex(true, "Global\\cfip-client-single", out created))
            {
                if (!created)
                {
                    MessageBox.Show("客户端已在运行。", "best-cf-ip client", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return 0;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainForm(cfg, log));
            }
            return 0;
        }
    }
}

internal static class AppIcon
{
    private static Icon _main;

    /// <summary>内嵌 app.ico（多尺寸），失败则退回 exe 图标。</summary>
    public static Icon Load()
    {
        if (_main != null) return _main;
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            using (var s = asm.GetManifestResourceStream("app.ico"))
            {
                if (s != null)
                {
                    var buf = new byte[s.Length];
                    int read = 0;
                    while (read < buf.Length)
                    {
                        int n = s.Read(buf, read, buf.Length - read);
                        if (n <= 0) break;
                        read += n;
                    }
                    using (var ms = new MemoryStream(buf, 0, read))
                    {
                        _main = new Icon(ms);
                        return _main;
                    }
                }
            }
        }
        catch { }
        try { _main = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        if (_main == null) _main = SystemIcons.Application;
        return _main;
    }
}