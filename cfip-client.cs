// Cloudflare IP 优选客户端（.NET Framework 4.x / WinForms / 单文件 / 零第三方依赖）
// 每小时：拉上游列表 -> 复测有效性与延迟 -> 生成 best-cf-ip.txt -> 推送 GitHub -> 刷新 hosts
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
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

        // CF API Token（用于一键部署 worker）同样 DPAPI 加密
        public string CfToken
        {
            get
            {
                var enc = Str("cfTokenDpapi", "");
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
                if (value == null || value.Length == 0) { Set("cfTokenDpapi", ""); Save(); return; }
                var enc = Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, DataProtectionScope.CurrentUser));
                Set("cfTokenDpapi", enc);
                Save();
            }
        }

        public static Config CreateDefault(string path)
        {
            var cfg = new Config();
            cfg.Path = path;
            var d = new Dictionary<string, string>();
            d["sourceUrls"] = "https://cdn.jsdelivr.net/gh/LancelotRar/best-cf-ips@main/best-cf-ip-scanned-top200.txt|https://raw.githubusercontent.com/LancelotRar/best-cf-ips/main/best-cf-ip-scanned-top200.txt";
            d["probeHost"] = "";
            d["probePath"] = "/cdn-cgi/trace";
            d["githubCheckPath"] = "https://api.github.com/rate_limit";
            d["concurrency"] = "16";
            d["round2Concurrency"] = "8";
            d["connectTimeoutMs"] = "800";
            d["httpTimeoutMs"] = "4000";
            d["probeBudgetMs"] = "12000";
            d["maxTtfbMs"] = "6000";
            d["minPass"] = "15";
            d["probeSamples"] = "3";
            d["adaptiveConcurrency"] = "true";
            d["speedTestEnabled"] = "true";
            d["speedTestPath"] = "https://raw.githubusercontent.com/torvalds/linux/master/kernel/sched/core.c";
            d["speedCapBytes"] = "524288";
            d["speedBitsLimit"] = "4194304";
            d["speedTop"] = "60";
            d["speedTestAsync"] = "true";
            d["speedConcurrency"] = "4";
            d["speedTimeLimitMs"] = "6000";
            d["speedLimitAbort"] = "3";
            d["repoOwner"] = "";
            d["repoName"] = "";
            d["repoBranch"] = "main";
            d["commitMessage"] = "chore: update best-cf-ip.txt [skip ci]";
            d["tokenDpapi"] = "";
            d["hostsEnabled"] = "true";
            d["hostsDomains"] = "";
            d["hostsVerify"] = "true";
            d["intervalMinutes"] = "60";
            d["runOnStart"] = "false";
            d["startMinimized"] = "false";
            d["logKeepDays"] = "14";
            d["githubWebProxy"] = "false";
            d["githubWebProxyPort"] = "443";
            d["githubWebProxyMode"] = "proxy";
            d["githubWebProxySystemProxy"] = "true";
            d["githubChainProxy"] = "";
            d["githubChainBreaker"] = "true";
            d["githubChainBreakerFails"] = "2";
            d["githubChainBreakerSeconds"] = "300";
            d["githubGitProxy"] = "true";
            d["githubProxyPort"] = "8080";
            d["githubProxyDomains"] = string.Join("|", GitHubWebProxy.Known);
            d["githubWebProxyUpstream"] = "";
            d["githubWebProxyPinnedIp"] = "";
            d["githubSlowTtfbMs"] = "5000";
            d["githubSlowFails"] = "1";
            d["githubSlowWindowSeconds"] = "60";
            d["githubSlowMinBytes"] = "65536";
            d["githubSlowMinKbps"] = "150";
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
        public double SpeedKbps;
        public string SpeedErr = "";
        public bool SpeedLimited;
        public string Colo = "";   // 第一轮 trace 里的机房码（SJC / HKG …）

        public double Score { get { return TlsMs + TtfbMs; } }
    }

    /// <summary>测速批次的汇总状态：连续 429 判定被限速就中止本轮。</summary>
    internal class SpeedOutcome
    {
        public int Limited;
        public bool Aborted;
        public int Skipped;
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
        public string BestColo = "";
        public double BestScore;
        public string Text = "";
        public bool HostsChanged;
        public string HostsIp = "";
        public List<ProbeResult> Top = new List<ProbeResult>();
        public List<ProbeResult> Round1Top = new List<ProbeResult>();
        public bool WantPublish;
    }

    internal static class Pipeline
    {
        // 172.64.149.89:443#SG 🇸🇬  /  104.17.20.215:443#US-102306-0001 🇺🇸
        private static readonly Regex EntryRe = new Regex(
            @"^(?<addr>\S+?:\d+)#\s*(?<cc>[A-Za-z]{2,3})(?:-(?<batch>\d{6}))?(?:-(?<seq>\d+))?(?<rest>\s.*)?$",
            RegexOptions.Compiled);

        public static async Task<RunResult> Run(Config cfg, Logger log, bool publish, bool updateHosts, Action<ProbeResult> onEach, bool skipSpeed = false, Action<int, int, int> onProgress = null)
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
                log.Write("候选项 " + cands.Count + " 个，开始第一轮复测（并发 " + cfg.Int("concurrency", 16) + "）");

                var sw = System.Diagnostics.Stopwatch.StartNew();
                var totalSw = System.Diagnostics.Stopwatch.StartNew();
                var r1 = await ProbeAll(cfg, cands, 1, cfg.Int("concurrency", 16), log, onEach, onProgress == null ? null : new Action<int, int>(delegate(int d, int t) { onProgress(d, t, 1); }));
                r.Round1Pass = r1.Count(x => x.Ok);
                log.Write("第一轮通过 " + r.Round1Pass + "/" + cands.Count + "（耗时 " + sw.Elapsed.TotalSeconds.ToString("0.0") + " s）");
                LogFailSummary(log, "第一轮", r1);
                sw.Restart();

                // 机房抖动抑制：优先与当前在用 IP 同机房（最多容忍 8% 的分数劣势）
                string curIp = GitHubWebProxy.SelectedIp();
                if (curIp.Length == 0) curIp = StateStore.BestIp();
                string curColo = r1.Where(x => x.Colo.Length > 0 && x.Cand.Ip == curIp).Select(x => x.Colo).FirstOrDefault() ?? "";
                if (curColo.Length == 0) curColo = StateStore.BestColo();
                if (curColo.Length > 0) log.Write("[stat] 当前最优 " + (curIp.Length > 0 ? curIp : "-") + " 在机房 " + curColo + "，同机房优先");

                var top1 = r1.Where(x => x.Ok && x.TtfbMs > 0 && x.TtfbMs <= cfg.Int("maxTtfbMs", 6000))
                             .OrderBy(x => ColoKey(x, curColo)).ToList();
                
                if (top1.Count == 0) throw new Exception("第一轮没有任何可用 IP");

                var round1All = top1;

                log.Write("第二轮复测全部 " + top1.Count + " 个");
                var r2 = await ProbeAll(cfg, top1.Select(x => x.Cand).ToList(), 2, cfg.Int("round2Concurrency", 8), log, onEach, onProgress == null ? null : new Action<int, int>(delegate(int d, int t) { onProgress(d, t, 2); }));

                // 第二轮不再打 trace，机房码从第一轮回填
                var coloMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var x in round1All) if (x.Colo.Length > 0) coloMap[x.Cand.Ip] = x.Colo;
                foreach (var x in r2)
                {
                    string c;
                    if (x.Colo.Length == 0 && coloMap.TryGetValue(x.Cand.Ip, out c)) x.Colo = c;
                }

                var good = r2.Where(x => x.Ok && x.TtfbMs > 0 && x.TtfbMs <= cfg.Int("maxTtfbMs", 6000))
                             .OrderBy(x => ColoKey(x, curColo)).ToList();
                r.Round2Pass = good.Count;
                LogFailSummary(log, "第二轮", r2);
                log.Write("第二轮通过 " + good.Count + "（耗时 " + sw.Elapsed.TotalSeconds.ToString("0.0") + " s）");
                sw.Restart();

                int minPass = cfg.Int("minPass", 15);
                if (good.Count < minPass) throw new Exception("达标 IP 只有 " + good.Count + " 个（阈值 " + minPass + "），本轮作废，不覆盖远端");

                var chosen = good.ToList();
                r.Round1Top = round1All;
                r.WantPublish = publish;
                if (cfg.Bool("speedTestEnabled", true) && round1All.Count > 0)
                {
                    if (skipSpeed)
                    {
                        log.Write("测速：交给界面后台执行（" + round1All.Count + " 个，完成后按速度倒序刷新列表并提交）");
                    }
                    else
                    {
                        log.Write("测速 " + round1All.Count + " 个（并发 " + cfg.Int("speedConcurrency", 8) + "，每个 " + (cfg.Int("speedCapBytes", 262144) / 1024) + " KB）…");
                        var so = new SpeedOutcome();
                        await SpeedAll(cfg, round1All, log, onEach, so).ConfigureAwait(false);
                        var sp = round1All.Where(x => x.SpeedKbps > 0).ToList();
                        log.Write("测速完成 " + sp.Count + "/" + round1All.Count + " 个" + (sp.Count > 0 ? "，最快 " + SpeedText(sp.Max(x => x.SpeedKbps)) + "/s" : ""));
                        log.Write("[time] 测速用时 " + sw.Elapsed.TotalSeconds.ToString("0.0") + " s");
                        MergeSpeeds(chosen, round1All);

                        if (!so.Aborted && sp.Count > 0)
                        {
                            var measured = chosen.Where(x => x.SpeedKbps > 0).ToList();
                            var rest = chosen.Where(x => x.SpeedKbps <= 0).ToList();
                            measured.Sort((a, b) => b.SpeedKbps.CompareTo(a.SpeedKbps));
                            rest.Sort((a, b) => a.Score.CompareTo(b.Score));
                            chosen = measured.Concat(rest).ToList();
                        }
                    }
                }
                r.Top = chosen;
                log.Write("列表显示 " + chosen.Count + " 条（总耗时 " + totalSw.Elapsed.TotalSeconds.ToString("0.0") + " s）");
                r.BestIp = chosen[0].Cand.Ip;
                r.BestColo = chosen[0].Colo;
                r.BestScore = chosen[0].Score;
                r.Text = Compose(chosen, DateTime.Now);
                log.Write("最优 " + chosen[0].Cand.Addr + "  TLS " + chosen[0].TlsMs.ToString("0") + "ms  TTFB " + chosen[0].TtfbMs.ToString("0") + "ms");

                if (publish)
                {
                    if (skipSpeed && cfg.Bool("speedTestEnabled", true))
                    {
                        r.PublishState = "wait-speed";
                        log.Write("发布：等后台测速完成后提交两个文件");
                    }
                    else
                    {
                        r.PublishState = await PublishBoth(cfg, round1All, chosen, r, log).ConfigureAwait(false);
                    }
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
                  .Append('-').Append((i + 1).ToString("0000")).Append(list[i].Cand.Rest);
                if (list[i].Colo.Length > 0) sb.Append(' ').Append(list[i].Colo);
                if (list[i].SpeedKbps > 0) sb.Append(' ').Append(SpeedText(list[i].SpeedKbps));
                sb.Append('\n');
            }
            return sb.ToString();
        }

        // 速度文本：>=1024 KB/s 写成 1.2M，否则 850K
        public static string SpeedText(double kbps)
        {
            if (kbps >= 1024.0) return (kbps / 1024.0).ToString("0.0") + "M";
            return kbps.ToString("0") + "K";
        }


        // 把第一轮测到的速度按 IP 合并到第二批 ProbeResult（第二轮是不同对象）
        public static void MergeSpeeds(List<ProbeResult> target, List<ProbeResult> source)
        {
            if (target == null || source == null) return;
            var map = new Dictionary<string, ProbeResult>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in source)
            {
                string key = s.Cand.Ip + ":" + s.Cand.Port;
                if (!map.ContainsKey(key)) map[key] = s;
            }
            foreach (var t in target)
            {
                ProbeResult s;
                if (map.TryGetValue(t.Cand.Ip + ":" + t.Cand.Port, out s))
                {
                    t.SpeedKbps = s.SpeedKbps;
                    t.SpeedErr = s.SpeedErr;
                }
            }
        }
        // 提交两个文件：第一轮通过 → best-cf-ip.txt；第二轮通过 → best-cf-ip-github.txt
        public static async Task<string> PublishBoth(Config cfg, List<ProbeResult> r1pass, List<ProbeResult> r2pass, RunResult r, Logger log)
        {
            var when = DateTime.Now;
            int pushed = 0;
            string s1 = await GitHub.PublishFile(cfg, "best-cf-ip.txt", Compose(r1pass, when), log).ConfigureAwait(false);
            if (s1 == "pushed") pushed++;
            string s2 = await GitHub.PublishFile(cfg, "best-cf-ip-github.txt", Compose(r2pass, when), log).ConfigureAwait(false);
            if (s2 == "pushed") pushed++;
            if (r != null) r.Published = pushed;
            if (pushed > 0) return "pushed";
            return "unchanged";
        }

        public static string DataOnly(string text)
        {
            if (text == null) return "";
            var lines = text.Replace("\r\n", "\n").Split('\n').Select(s => s.Trim()).Where(s => s.Length > 0 && !s.StartsWith("#"));
            return string.Join("\n", lines.ToArray());
        }

        private static async Task<List<ProbeResult>> ProbeAll(Config cfg, List<Candidate> cands, int round, int conc, Logger log, Action<ProbeResult> onEach, Action<int, int> onTick)
        {
            int maxConc = Math.Max(1, conc);
            int cur = maxConc;
            int samples = round >= 2 ? Math.Max(1, Math.Min(5, cfg.Int("probeSamples", 1))) : 1;
            bool adapt = cfg.Bool("adaptiveConcurrency", false);
            var all = new List<ProbeResult>();
            int idx = 0;
            while (idx < cands.Count)
            {
                var batch = cands.Skip(idx).Take(cur).ToList();
                idx += batch.Count;
                var part = (await Task.WhenAll(batch.Select(c => ProbeSample(cfg, c, round, samples))).ConfigureAwait(false)).ToList();
                if (onEach != null) foreach (var pr in part) { try { onEach(pr); } catch { } }
                all.AddRange(part);
                if (onTick != null) { try { onTick(all.Count, cands.Count); } catch { } }

                if (adapt && part.Count > 0)
                {
                    double fail = part.Count(x => !x.Ok) / (double)part.Count;
                    int next = cur;
                    if (fail > 0.25 && cur > 8) next = Math.Max(8, cur / 2);
                    else if (fail < 0.05 && cur < maxConc) next = Math.Min(maxConc, cur + 8);
                    if (next != cur)
                    {
                        log.Write("[adapt] 失败率 " + (fail * 100).ToString("0") + "%，并发 " + cur + " -> " + next);
                        cur = next;
                    }
                }
            }
            return all;
        }

        // 多次采样：TLS 取最小（最乐观），TTFB/连接取中位数；成功次数不足一半视为失败
        private static async Task<ProbeResult> ProbeSample(Config cfg, Candidate cand, int round, int samples)
        {
            var oks = new List<ProbeResult>();
            string lastErr = "";
            for (int i = 0; i < samples; i++)
            {
                var one = await ProbeOne(cfg, cand, round).ConfigureAwait(false);
                if (one.Ok) oks.Add(one); else lastErr = one.Err == null ? "" : one.Err;
                if (i + 1 < samples) await Task.Delay(120).ConfigureAwait(false);
            }

            if (oks.Count == 0)
                return new ProbeResult { Cand = cand, Round = round, Ok = false, Err = lastErr };

            int need = Math.Max(1, (samples + 1) / 2);
            var res = new ProbeResult { Cand = cand, Round = round, Ok = oks.Count >= need };
            res.ConnectMs = Median(oks.Select(x => x.ConnectMs).ToList());
            res.TlsMs = oks.Min(x => x.TlsMs);
            res.TtfbMs = Median(oks.Select(x => x.TtfbMs).ToList());
            res.Colo = oks.Select(x => x.Colo).FirstOrDefault(c => !string.IsNullOrEmpty(c)) ?? "";
            if (!res.Ok) res.Err = "仅 " + oks.Count + "/" + samples + " 次成功";
            return res;
        }

        // 同机房优先：分数给 8% 的容差，避免机房之间来回跳
        private static double ColoKey(ProbeResult pr, string colo)
        {
            return colo.Length > 0 && pr.Colo == colo ? pr.Score * 0.92 : pr.Score;
        }

        // 失败归类，用于每轮结束后的分布统计
        private static string FailKind(string err)
        {
            if (string.IsNullOrEmpty(err)) return "其它";
            if (err.IndexOf("超出总预算", StringComparison.Ordinal) >= 0) return "预算超时";
            if (err.IndexOf("连接超时", StringComparison.Ordinal) >= 0) return "连接超时";
            if (err.IndexOf("读取数据", StringComparison.Ordinal) >= 0 ||
                err.IndexOf("没有正确答复", StringComparison.Ordinal) >= 0) return "读超时";
            if (err.IndexOf("无响应", StringComparison.Ordinal) >= 0) return "无响应";
            if (err.IndexOf("不含 colo", StringComparison.Ordinal) >= 0) return "无 colo";
            if (err.IndexOf("非 rate_limit", StringComparison.Ordinal) >= 0 ||
                err.IndexOf("GitHub 响应异常", StringComparison.Ordinal) >= 0) return "GitHub 异常响应";
            if (Regex.IsMatch(err, @"\b403\b")) return "GitHub 403";
            if (Regex.IsMatch(err, @"\b429\b")) return "429 限速";
            if (Regex.IsMatch(err, @"\b5\d\d\b")) return "5xx";
            if (err.IndexOf("SSPI", StringComparison.OrdinalIgnoreCase) >= 0 ||
                err.IndexOf("SSL", StringComparison.OrdinalIgnoreCase) >= 0 ||
                err.IndexOf("TLS", StringComparison.OrdinalIgnoreCase) >= 0 ||
                err.IndexOf("身份验证", StringComparison.Ordinal) >= 0 ||
                err.IndexOf("远程证书", StringComparison.Ordinal) >= 0) return "TLS 失败";
            if (err.IndexOf("HTTP", StringComparison.Ordinal) >= 0) return "HTTP 其它";
            if (err.IndexOf("Socket", StringComparison.OrdinalIgnoreCase) >= 0 ||
                err.IndexOf("连接", StringComparison.Ordinal) >= 0) return "连接失败";
            return "其它";
        }

        private static void LogFailSummary(Logger log, string round, List<ProbeResult> all)
        {
            var bad = all.Where(x => !x.Ok).ToList();
            if (bad.Count == 0) return;
            var groups = bad.GroupBy(x => FailKind(x.Err)).OrderByDescending(g => g.Count()).ToList();
            log.Write("[stat] " + round + "失败 " + bad.Count + "/" + all.Count + "：" +
                      string.Join("、", groups.Select(g => g.Key + " " + g.Count()).ToArray()));
            foreach (var g in groups.Take(3))
            {
                var sample = g.Select(x => x.Err).FirstOrDefault(e => !string.IsNullOrEmpty(e)) ?? "";
                if (sample.Length > 100) sample = sample.Substring(0, 100);
                log.Write("[stat]   " + g.Key + " 例: " + sample);
            }
        }

        private static double Median(List<double> v)
        {
            if (v == null || v.Count == 0) return 0;
            v.Sort();
            int m = v.Count / 2;
            return v.Count % 2 == 1 ? v[m] : (v[m - 1] + v[m]) / 2.0;
        }

        // 吞吐测速：对分数靠前的若干 IP 下载一段固定上限的字节，算 KB/s
        internal static async Task SpeedAll(Config cfg, List<ProbeResult> list, Logger log, Action<ProbeResult> onEach, SpeedOutcome outcome = null)
        {
            int top = cfg.Int("speedTop", 0);
            int conc = Math.Max(1, cfg.Int("speedConcurrency", 8));
            int limitAbort = Math.Max(0, cfg.Int("speedLimitAbort", 3));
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
                }))).ConfigureAwait(false);

                int lim = flags.Count(f => f);
                if (lim > 0) streak += lim; else streak = 0;
                if (outcome != null) outcome.Limited += lim;

                // 连续 429：被判限速，继续测只会污染速度数据
                if (limitAbort > 0 && streak >= limitAbort)
                {
                    int skipped = targets.Count - (i + batch.Count);
                    for (int k = i + batch.Count; k < targets.Count; k++) targets[k].SpeedErr = "限速中止";
                    if (outcome != null) { outcome.Aborted = true; outcome.Skipped = skipped; }
                    if (log != null)
                        log.Write("[speed] 连续 " + streak + " 个 429，中止本轮测速（剩余 " + skipped +
                                  " 个未测；速度数据不可信，列表按延迟排序）");
                    return;
                }
                if (i + conc < targets.Count) await Task.Delay(150).ConfigureAwait(false);
            }
        }

        private static void SpeedSync(Config cfg, ProbeResult pr)
        {
            var sw = new Stopwatch();
            try
            {
                var host = cfg.Str("probeHost", "");
                var path = cfg.Str("speedTestPath", "https://raw.githubusercontent.com/torvalds/linux/master/kernel/sched/core.c");
                if (path.Length == 0 || path[0] != '/') path = "/" + path;
                int cap = Math.Max(32768, cfg.Int("speedCapBytes", 262144));

                using (var sock = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
                {
                    var ar = sock.BeginConnect(pr.Cand.Ip, pr.Cand.Port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(cfg.Int("connectTimeoutMs", 800)))
                        throw new TimeoutException("TCP 连接超时");
                    sock.EndConnect(ar);

                    int io = Math.Max(6000, cfg.Int("httpTimeoutMs", 4000) * 2);
                    sock.ReceiveTimeout = io;
                    sock.SendTimeout = io;

                    using (var ns = new NetworkStream(sock, false))
                    using (var ssl = new SslStream(ns, false))
                    {
                        ssl.AuthenticateAsClient(host);
                        var req = "GET " + path + " HTTP/1.1\r\nHost: " + host +
                                  "\r\nUser-Agent: cfip-client/1.0\r\nAccept: */*\r\nAccept-Encoding: identity\r\nRange: bytes=0-" +
                                  (cap - 1) + "\r\nConnection: close\r\n\r\n";
                        var rb = Encoding.ASCII.GetBytes(req);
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

                        var head = Encoding.ASCII.GetString(header.ToArray());
                        bool okHead = head.IndexOf(" 200 ", StringComparison.Ordinal) >= 0 ||
                                      head.IndexOf(" 206 ", StringComparison.Ordinal) >= 0;
                        if (!okHead)
                        {
                            var line = head.Replace("\r", " ").Replace("\n", " ").Trim();
                            if (head.IndexOf(" 429 ", StringComparison.Ordinal) >= 0)
                            {
                                pr.SpeedLimited = true;
                                throw new Exception("429 限速");
                            }
                            if (line.Length > 80) line = line.Substring(0, 80);
                            throw new Exception("HTTP " + line);
                        }

                        sw.Start();
                        var buf = new byte[16384];
                        long total = 0;
                        double firstAt = 0, lastAt = 0;
                        long bitsLimit = (long)Math.Max(300000, cfg.Int("speedBitsLimit", 1000000));
                        int timeLimit = Math.Max(1000, cfg.Int("speedTimeLimitMs", 4000));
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
                            if (lastAt > timeLimit) break;
                        }

                        if (total < 16384) throw new Exception("样本过小 " + total + "B");
                        double ms = Math.Max(1, lastAt - firstAt);
                        pr.SpeedKbps = total / 1024.0 / (ms / 1000.0);
                        pr.SpeedErr = "";
                    }
                }
            }
            catch (Exception ex)
            {
                pr.SpeedKbps = 0;
                pr.SpeedErr = ex.Message;
            }
        }

        // 综合分：分数按 (1-w) 权重，1MB 下载耗时按 w 权重（KB/s → ms）
        private static double EffectiveScore(ProbeResult pr, double w)
        {
            double baseScore = pr.TlsMs + pr.TtfbMs;
            if (pr.SpeedKbps <= 0) return baseScore;
            double dl = 1024.0 / pr.SpeedKbps * 1000.0;
            return baseScore * (1 - w) + dl * w;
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
                    if (!ar.AsyncWaitHandle.WaitOne(cfg.Int("connectTimeoutMs", 800)))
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
                        ssl.AuthenticateAsClient(cfg.Str("probeHost", ""));
                        res.TlsMs = sw.Elapsed.TotalMilliseconds;

                        var host = cfg.Str("probeHost", "");
                        var path = res.Round >= 2
                            ? cfg.Str("githubCheckPath", "https://api.github.com/rate_limit")
                            : cfg.Str("probePath", "/cdn-cgi/trace");
                        if (path.Length == 0 || path[0] != '/') path = "/" + path;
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
                        if (body.Length == 0) throw new Exception("无响应（0 字节）");
                        if (body.IndexOf(" 200 ", StringComparison.Ordinal) < 0 && !body.StartsWith("HTTP/1.1 200"))
                        {
                            var head = body.Length > 80 ? body.Substring(0, 80) : body;
                            head = head.Replace("\r", " ").Replace("\n", " ").Trim();
                            throw new Exception("HTTP " + head);
                        }
                        if (res.Round >= 2)
                        {
                            if (body.IndexOf("error code", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                body.IndexOf("403 Forbidden", StringComparison.OrdinalIgnoreCase) >= 0)
                                throw new Exception("GitHub 返回 403/错误页");
                            if (body.IndexOf("\"rate\"", StringComparison.Ordinal) < 0)
                                throw new Exception("GitHub 响应异常（非 rate_limit）");
                        }
                        else
                        {
                            var cm = Regex.Match(body, "colo=([A-Za-z0-9]+)");
                            if (!cm.Success) throw new Exception("响应内容不含 colo");
                            res.Colo = cm.Groups[1].Value.ToUpperInvariant();
                        }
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
            using (var http = HttpClientFactory.CreateNoProxy(null))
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
        // 系统代理不参与，强制直连
        public static HttpClient CreateNoProxy(string token)
        {
            return Create(token, true);
        }

        private static HttpClientHandler NoProxyHandler()
        {
            var handler = new HttpClientHandler();
            handler.UseProxy = false;
            handler.AllowAutoRedirect = true;
            return handler;
        }

        public static HttpClient Create(string token)
        {
            return Create(token, false);
        }

        public static HttpClient Create(string token, bool noProxy)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;
            var h = noProxy ? new HttpClient(NoProxyHandler()) : new HttpClient();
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
            return await PublishFile(cfg, "best-cf-ip.txt", text, log).ConfigureAwait(false);
        }

        // 发布单个文件；返回 pushed / unchanged
        public static async Task<string> PublishFile(Config cfg, string path, string text, Logger log)
        {
            var token = cfg.Token;
            if (token.Length == 0) throw new Exception("没有配置 GitHub token，无法发布");
            var owner = cfg.Str("repoOwner", "");
            var repo = cfg.Str("repoName", "best-cf-ip");
            var branch = cfg.Str("repoBranch", "main");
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
        private const string CbBegin = "# >>> custom hosts managed (do not edit) >>>";
        private const string CbEnd = "# <<< custom hosts managed <<<";

        public static string HostsPath
        {
            get { return Path.Combine(Environment.SystemDirectory, @"drivers\etc\hosts"); }
        }

        // 内置的 Cloudflare 官网域名：始终写入 hosts，不在配置界面暴露
        public const string BuiltinDomains = "dash.cloudflare.com|www.cloudflare.com|developers.cloudflare.com";

        private static string[] Domains(Config cfg)
        {
            var all = new List<string>();
            foreach (var d in cfg.List("hostsDomains", ""))
            {
                var s = (d ?? "").Trim();
                if (s.Length > 0) all.Add(s);
            }
            foreach (var d in BuiltinDomains.Split('|'))
            {
                var s = d.Trim();
                if (s.Length > 0) all.Add(s);
            }
            return all.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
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

        public static HashSet<string> ReadManagedIps(Config cfg)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!File.Exists(HostsPath)) return set;
                var text = File.ReadAllText(HostsPath, Encoding.UTF8);
                var m = Regex.Match(text, Regex.Escape(Begin) + @"[\s\S]*?" + Regex.Escape(End));
                if (!m.Success) return set;
                foreach (Match mm in Regex.Matches(m.Value, @"^\s*(\d{1,3}(?:\.\d{1,3}){3})\s+\S+", RegexOptions.Multiline))
                    set.Add(mm.Groups[1].Value);
            }
            catch { }
            return set;
        }

        public class ApplyResult
        {
            public bool Ok;
            public bool Changed;
            public string Message = "";
        }

        public static ApplyResult Apply(Config cfg, string ip, Logger log)
        {
            return Apply(cfg, ip, log, true);
        }

        public static ApplyResult Apply(Config cfg, string ip, Logger log, bool verify)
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
            var prevIp = ReadManagedIp(cfg);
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

            if (verify && cfg.Bool("hostsVerify", true))
            {
                var bad = 0;
                foreach (var d in domains)
                {
                    if (!Verify(d)) { bad++; log.Write("[warn] 校验失败: " + d); }
                }
                if (bad > domains.Length / 2)
                {
                    if (!string.IsNullOrEmpty(prevIp) && prevIp != ip)
                    {
                        var rb = new StringBuilder();
                        rb.Append(Begin).Append(nl);
                        foreach (var d in domains) rb.Append(prevIp).Append(' ').Append(d).Append(nl);
                        rb.Append(End).Append(nl);
                        try
                        {
                            File.WriteAllText(path, ReplaceBlock(next, Begin, End, rb.ToString(), nl), enc);
                            FlushDns();
                            res.Ok = true;
                            res.Message = "hosts 校验失败 " + bad + "/" + domains.Length + "，已回退到上一轮 IP " + prevIp;
                            log.Write("[warn] " + res.Message);
                        }
                        catch (Exception rex)
                        {
                            res.Ok = false;
                            res.Message = "hosts 校验失败 " + bad + "/" + domains.Length + "，回退写盘失败: " + rex.Message;
                            log.Write("[error] " + res.Message);
                        }
                    }
                    else
                    {
                        res.Ok = false;
                        res.Message = "hosts 校验失败 " + bad + "/" + domains.Length + "，保留写入但请人工确认";
                        log.Write("[error] " + res.Message);
                    }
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

        /// <summary>读取 Cloudflare 块的每一行（"ip domain"，保持块内顺序）。</summary>
        public static List<string> ReadManagedLines()
        {
            var lines = new List<string>();
            try
            {
                if (!File.Exists(HostsPath)) return lines;
                var text = File.ReadAllText(HostsPath, Encoding.UTF8);
                var m = Regex.Match(text, Regex.Escape(Begin) + "[\\s\\S]*?" + Regex.Escape(End));
                if (!m.Success) return lines;
                foreach (Match line in Regex.Matches(m.Value, @"^[ \t]*(?<ip>\S+)[ \t]+(?<d>[^\s#]+)", RegexOptions.Multiline))
                {
                    var ip = line.Groups["ip"].Value;
                    if (ip.StartsWith("#") || ip.StartsWith(";")) continue;
                    if (!Regex.IsMatch(ip, @"^\d{1,3}(?:\.\d{1,3}){3}$")) continue;
                    lines.Add(ip + " " + line.Groups["d"].Value);
                }
            }
            catch { }
            return lines;
        }

        /// <summary>读取自定义块内容（原样，不含块标记）。</summary>
        public static string ReadCustomText()
        {
            try
            {
                if (!File.Exists(HostsPath)) return "";
                var text = File.ReadAllText(HostsPath, Encoding.UTF8);
                var m = Regex.Match(text, Regex.Escape(CbBegin) + "[\\s\\S]*?" + Regex.Escape(CbEnd));
                if (!m.Success) return "";
                var inner = m.Value;
                inner = inner.Substring(CbBegin.Length);
                inner = inner.Substring(0, inner.Length - CbEnd.Length);
                return inner.Trim('\r', '\n');
            }
            catch { }
            return "";
        }

        /// <summary>写入自定义块；lines 为空时删除该块。</summary>
        public static ApplyResult ApplyCustom(Config cfg, List<string> lines, Logger log)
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
                next = Regex.Replace(text, Regex.Escape(CbBegin) + "[\\s\\S]*?" + Regex.Escape(CbEnd) + "\\s*(\\r?\\n)?", "");
            }
            else
            {
                var block = new StringBuilder();
                block.Append(CbBegin).Append(nl);
                foreach (var l in lines) block.Append(l).Append(nl);
                block.Append(CbEnd).Append(nl);
                next = ReplaceBlock(text, CbBegin, CbEnd, block.ToString(), nl);
            }

            if (next == text)
            {
                res.Ok = true;
                res.Changed = false;
                res.Message = "自定义 hosts 无需变更";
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
            res.Message = "自定义 hosts 已更新（" + (lines == null ? 0 : lines.Count) + " 行）";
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
                using (var http = HttpClientFactory.CreateNoProxy(null))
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

        /// <summary>最近一次测速选出的最优 IP（空表示没有记录）。</summary>
        public static string BestIp()
        {
            try
            {
                var p = Path();
                if (!File.Exists(p)) return "";
                foreach (var ln in File.ReadAllLines(p, Encoding.UTF8))
                {
                    if (ln.StartsWith("best=", StringComparison.Ordinal))
                        return ln.Substring(5).Trim();
                }
            }
            catch { }
            return "";
        }

        /// <summary>最近一次测速选出的最优 IP 所在机房（空表示没有记录）。</summary>
        public static string BestColo()
        {
            try
            {
                var p = Path();
                if (!File.Exists(p)) return "";
                foreach (var ln in File.ReadAllLines(p, Encoding.UTF8))
                {
                    if (ln.StartsWith("bestcolo=", StringComparison.Ordinal))
                        return ln.Substring(9).Trim();
                }
            }
            catch { }
            return "";
        }

        /// <summary>最近一次测速的候选 IP 列表（state.ini 里的 row= 行，按得分从高到低）。</summary>
        public static List<string> Rows()
        {
            var list = new List<string>();
            try
            {
                var p = Path();
                if (!File.Exists(p)) return list;
                foreach (var ln in File.ReadAllLines(p, Encoding.UTF8))
                {
                    if (!ln.StartsWith("row=", StringComparison.Ordinal)) continue;
                    var body = ln.Substring(4);
                    int tab = body.IndexOf('\t');
                    var ip = (tab > 0 ? body.Substring(0, tab) : body).Trim();
                    if (ip.Length > 0 && !list.Contains(ip)) list.Add(ip);
                }
            }
            catch { }
            return list;
        }

        /// <summary>state.ini 的写入时间，用来发现测速结果更新。</summary>
        public static DateTime Stamp()
        {
            try
            {
                var p = Path();
                return File.Exists(p) ? File.GetLastWriteTimeUtc(p) : DateTime.MinValue;
            }
            catch { return DateTime.MinValue; }
        }

        public static void Save(RunResult r)
        {
            var sb = new StringBuilder();
            sb.AppendLine("time=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("success=" + r.Success);
            sb.AppendLine("error=" + r.Error);
            sb.AppendLine("best=" + r.BestIp);
            sb.AppendLine("bestcolo=" + r.BestColo);
            sb.AppendLine("score=" + r.BestScore.ToString("0"));
            sb.AppendLine("hosts=" + r.HostsIp);
            sb.AppendLine("candidates=" + r.Candidates);
            sb.AppendLine("r1=" + r.Round1Pass);
            sb.AppendLine("r2=" + r.Round2Pass);
            sb.AppendLine("publish=" + r.PublishState);
            foreach (var pr in r.Top)
                sb.AppendLine("row=" + pr.Cand.Ip + "\t" + pr.Cand.Country + "\t" + pr.ConnectMs.ToString("0") +
                              "\t" + pr.TlsMs.ToString("0") + "\t" + pr.TtfbMs.ToString("0") + "\t" + pr.Score.ToString("0") +
                              "\t" + (pr.SpeedKbps > 0 ? pr.SpeedKbps.ToString("0") : "") + "\t" + pr.Colo);
            File.WriteAllText(Path(), sb.ToString(), new UTF8Encoding(false));
        }
    }

    /// <summary>方案 1：hosts 把 github.com 指向 127.0.0.1，本地 443 反向代理转发到 Cloudflare Worker 上游。</summary>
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
            "github.githubassets.com",
            "alive.github.com",
            "collector.github.com",
            "api.individual.githubcopilot.com",
            "exp.individual.githubcopilot.com"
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
        private static int _proxyPort;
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
            return cfg.Str("githubWebProxyUpstream", "").TrimEnd('/');
        }

        /// <summary>当前使用的上游 IP（空表示走 DNS）。</summary>
        private static string UpstreamIp()
        {
            lock (_ipLock) return _ipCurrent;
        }

        /// <summary>当前使用的上游 IP，供界面高亮用（空表示走 DNS）。</summary>
        public static string SelectedIp()
        {
            return UpstreamIp();
        }

        /// <summary>手动指定 IP 时校验它能否访问 GitHub。失败时返回错误描述。</summary>
        public static bool VerifyIp(Config cfg, Logger log, string ip, out string error)
        {
            _cfg = cfg;
            _log = log;
            error = "";
            ip = (ip ?? "").Trim();
            if (ip.Length == 0) { error = "IP 为空"; return false; }
            string up = Upstream(cfg);
            if (up.Length == 0) { error = "未配置 GitHub 代理上游"; return false; }
            string upHost;
            try { upHost = new Uri(up).Host; }
            catch { error = "GitHub 代理上游地址无效: " + up; return false; }
            if (string.IsNullOrEmpty(upHost)) { error = "GitHub 代理上游地址无效: " + up; return false; }
            return VerifyGitHub(upHost, ip, out error);
        }

        /// <summary>手动指定上游 IP（IP 列表右键菜单）。返回 false 表示 IP 为空。</summary>
        public static bool SetUpstreamIp(string ip, Logger log)
        {
            return SetUpstreamIp(ip, _cfg, log);
        }

        public static bool SetUpstreamIp(string ip, Config cfg, Logger log)
        {
            ip = (ip ?? "").Trim();
            if (ip.Length == 0) return false;
            IpReload(false);
            lock (_ipLock)
            {
                int i = _ipList.FindIndex(delegate(string x) { return string.Equals(x, ip, StringComparison.Ordinal); });
                if (i < 0) { _ipList.Insert(0, ip); i = 0; }
                _ipIndex = i;
                _ipCurrent = ip;
                _ipInit = true;
                _ipExhausted = false;
                _ipDnsUntil = 0;
                ResetSlowState(ip);
            }
            if (cfg != null)
            {
                try { cfg.Set("githubWebProxyPinnedIp", ip); cfg.Save(); } catch { }
            }
            PoolClear();
            if (log != null)
                log.Write("[webproxy] 已指定并固定上游 IP " + ip + (IsRunning ? "（新连接立即生效）" : "（启动代理后生效）"));
            return true;
        }

        /// <summary>手动指定的 IP 校验失败时取消固定并切下一个候选。</summary>
        public static void RejectUpstreamIp(string ip, Config cfg, Logger log)
        {
            ip = (ip ?? "").Trim();
            if (ip.Length == 0) return;
            if (cfg != null && string.Equals(cfg.Str("githubWebProxyPinnedIp", "").Trim(), ip, StringComparison.OrdinalIgnoreCase))
            {
                try { cfg.Set("githubWebProxyPinnedIp", ""); cfg.Save(); } catch { }
                if (log != null) log.Write("[webproxy] 固定 IP " + ip + " 校验失败，已取消固定");
            }
            IpFail(ip, "手动校验失败");
        }

        // ---- 上游 IP 池 ----
        // 候选来自 state.ini 的测速结果（best + row 行，按得分排序）。
        // 不做定时探测：真正发请求时连不上/TLS 失败/20 秒无响应，就判定该 IP 不可用，
        // 按列表切下一个并立即重试本次请求；整个列表都失败才回落 DNS，5 分钟后随下一次请求重试列表。
        private static readonly object _ipLock = new object();
        private static List<string> _ipList = new List<string>();
        private static int _ipIndex = -1;
        private static string _ipCurrent = "";
        private static bool _ipInit;
        private static bool _ipExhausted;
        private static long _ipDnsUntil;
        private static DateTime _ipStamp = DateTime.MinValue;
        private const int IpDnsRetryMs = 300000;
        private sealed class SlowState
        {
            public readonly Queue<long> Times = new Queue<long>();
        }
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SlowState> _ipSlowStates =
            new System.Collections.Concurrent.ConcurrentDictionary<string, SlowState>(StringComparer.OrdinalIgnoreCase);
        private static readonly object _ipSlowLock = new object();

        private static void ResetSlowState(string ip)
        {
            if (ip == null || ip.Length == 0) return;
            SlowState st;
            _ipSlowStates.TryRemove(ip, out st);
        }

        private static void IpReload(bool force)
        {
            var stamp = StateStore.Stamp();
            if (!force && stamp == _ipStamp) return;
            _ipStamp = stamp;
            var list = StateStore.Rows();
            var best = StateStore.BestIp();
            if (best.Length > 0 && list.IndexOf(best) < 0) list.Insert(0, best);
            string pinned = _cfg != null ? _cfg.Str("githubWebProxyPinnedIp", "").Trim() : "";
            if (pinned.Length > 0 && list.IndexOf(pinned) < 0) list.Insert(0, pinned);
            lock (_ipLock)
            {
                _ipList = list;
                if (list.Count == 0) { _ipIndex = -1; _ipCurrent = ""; _ipInit = true; return; }
                int i = _ipCurrent.Length > 0 ? list.IndexOf(_ipCurrent) : -1;
                if (i >= 0) { _ipIndex = i; }
                else if (!_ipInit || !_ipExhausted)
                {
                    int p = pinned.Length > 0 ? list.IndexOf(pinned) : -1;
                    if (p >= 0) { _ipIndex = p; _ipCurrent = list[p]; }
                    else { _ipIndex = 0; _ipCurrent = list[0]; }
                }
                _ipInit = true;
            }
        }

        /// <summary>当前 IP 不可用：按列表切下一个，全部失败则回落 DNS。</summary>
        private static void IpFail(string ip, string why)
        {
            string next;
            int idx, total;
            bool clearPin = false;
            lock (_ipLock)
            {
                if (ip.Length > 0 && !string.Equals(ip, _ipCurrent, StringComparison.Ordinal)) return;
                ResetSlowState(ip);
                _ipVerified.Remove(ip);
                _ipVerifying.Remove(ip);
                string pinned = _cfg != null ? _cfg.Str("githubWebProxyPinnedIp", "").Trim() : "";
                clearPin = ip.Length > 0 && pinned.Length > 0 && string.Equals(pinned, ip, StringComparison.OrdinalIgnoreCase);
                total = _ipList.Count;
                idx = _ipIndex + 1;
                if (total == 0 || idx >= total)
                {
                    _ipCurrent = "";
                    _ipIndex = -1;
                    _ipExhausted = true;
                    _ipDnsUntil = DateTime.UtcNow.Ticks + IpDnsRetryMs * 10000L;
                    idx = total;
                }
                else
                {
                    _ipIndex = idx;
                    _ipCurrent = _ipList[idx];
                }
                next = _ipCurrent;
            }
            if (clearPin && _cfg != null)
            {
                try { _cfg.Set("githubWebProxyPinnedIp", ""); _cfg.Save(); } catch { }
            }
            PoolClear();
            if (_log != null)
                _log.Write("[webproxy] 上游 IP " + ip + " 不可用（" + why + "），切换到 " +
                           (next.Length > 0 ? next + "（" + (idx + 1) + "/" + total + "）" : "DNS 解析，5 分钟后重试 IP 列表") +
                           (clearPin ? "，已取消固定 IP" : ""));
        }

        /// <summary>滑动时间窗口内累计慢响应，达到阈值立即切换候选；快请求不会清空已有慢响应证据。</summary>
        private static void RecordSlowUpstream(string ip, string detail, Logger log)
        {
            if (ip == null || ip.Length == 0) return;
            if (!string.Equals(ip, UpstreamIp(), StringComparison.Ordinal)) return;
            int limit = _cfg != null ? Math.Max(1, _cfg.Int("githubSlowFails", 1)) : 1;
            int windowSec = _cfg != null ? Math.Max(5, Math.Min(600, _cfg.Int("githubSlowWindowSeconds", 60))) : 60;
            long now = DateTime.UtcNow.Ticks;
            long cutoff = now - TimeSpan.FromSeconds(windowSec).Ticks;
            int count = 0;
            bool trigger = false;
            lock (_ipSlowLock)
            {
                SlowState st;
                if (!_ipSlowStates.TryGetValue(ip, out st))
                {
                    st = new SlowState();
                    _ipSlowStates[ip] = st;
                }
                st.Times.Enqueue(now);
                while (st.Times.Count > 0 && st.Times.Peek() < cutoff) st.Times.Dequeue();
                count = st.Times.Count;
                if (count >= limit)
                {
                    st.Times.Clear();
                    trigger = true;
                }
            }
            if (trigger)
            {
                if (log != null)
                    log.Write("[webproxy] IP " + ip + " 在 " + windowSec + " 秒内 " + count +
                              " 次响应异常（" + detail + "），自动切换下一个");
                IpFail(ip, "响应慢");
            }
            else if (log != null)
            {
                log.Write("[webproxy] IP " + ip + " 响应慢（" + detail + "，" + count + "/" + limit + "）");
            }
        }

        /// <summary>当前 IP 首字节过慢时记录慢响应。</summary>
        private static void NoteUpstreamTtfb(string ip, int status, long ttfbMs, Logger log)
        {
            if (ip == null || ip.Length == 0) return;
            if (status == 0 || status == 101 || status == 403 || status == 429 || status == 502 || status == 503) return;
            if (!string.Equals(ip, UpstreamIp(), StringComparison.Ordinal)) return;
            int limitMs = _cfg != null ? Math.Max(1500, _cfg.Int("githubSlowTtfbMs", 5000)) : 5000;
            if (ttfbMs < limitMs) return;
            RecordSlowUpstream(ip, "TTFB " + ttfbMs + "ms", log);
        }

        /// <summary>响应正文吞吐过慢同样判为慢响应，覆盖“首字节快但正文卡”的情况。</summary>
        private static void NoteUpstreamBody(string ip, int status, long bodyMs, long bytes, Logger log)
        {
            if (ip == null || ip.Length == 0) return;
            if (status == 0 || status == 101 || status == 403 || status == 429 || status == 502 || status == 503) return;
            if (!string.Equals(ip, UpstreamIp(), StringComparison.Ordinal)) return;
            int minBytes = _cfg != null ? Math.Max(8192, _cfg.Int("githubSlowMinBytes", 65536)) : 65536;
            if (bytes < minBytes || bodyMs <= 0) return;
            int minKbps = _cfg != null ? Math.Max(10, _cfg.Int("githubSlowMinKbps", 150)) : 150;
            double kbps = bytes / 1024.0 / (bodyMs / 1000.0);
            if (kbps < minKbps)
                RecordSlowUpstream(ip, "正文 " + kbps.ToString("0") + "KB/s", log);
        }

        /// <summary>整个列表都失败过：过了冷却期，下一次连接重新从第一个候选开始试。</summary>
        private static void IpRetryIfDue()
        {
            string first = "";
            int total = 0;
            lock (_ipLock)
            {
                if (!_ipExhausted || _ipCurrent.Length > 0) return;
                if (_ipDnsUntil > 0 && DateTime.UtcNow.Ticks < _ipDnsUntil) return;
                _ipExhausted = false;
                _ipDnsUntil = 0;
                if (_ipList.Count > 0) { _ipIndex = 0; _ipCurrent = _ipList[0]; first = _ipCurrent; total = _ipList.Count; }
            }
            if (first.Length > 0 && _log != null)
                _log.Write("[webproxy] 重新尝试优选 IP " + first + "（" + total + " 个候选）");
        }

        // ---- 上游连接复用 ----
        // 每个请求都重新 TCP+TLS 握手到 Cloudflare 约 0.4s，一次页面几十个资源时这就是主要开销。
        // 复用要求精确知道响应体边界，所以按 Content-Length / chunked 拷贝，绝不能读到 EOF 再用。
        private sealed class UpConn
        {
            public TcpClient Tcp;
            public SslStream Ssl;
            public string Key;
            public string Ip;
            public long LastUsed;
            public bool Reused;
        }

        private static readonly List<UpConn> _pool = new List<UpConn>();
        private static readonly object _poolLock = new object();
        private const int PoolMax = 12;
        private const int PoolIdleTicks = 60 * 1000 * 10000;   // 60s

        private static void PoolClose(UpConn c)
        {
            if (c == null) return;
            try { if (c.Ssl != null) c.Ssl.Dispose(); } catch { }
            try { if (c.Tcp != null) c.Tcp.Close(); } catch { }
        }

        private static bool PoolAlive(UpConn c)
        {
            try
            {
                var s = c.Tcp.Client;
                if (s == null || !s.Connected) return false;
                // 有可读数据说明对面提前关了连接或来了意外报文，别复用
                return !(s.Poll(0, SelectMode.SelectRead) && s.Available == 0);
            }
            catch { return false; }
        }

        private static UpConn PoolTake(string key)
        {
            lock (_poolLock)
            {
                for (int i = _pool.Count - 1; i >= 0; i--)
                {
                    var c = _pool[i];
                    if (!string.Equals(c.Key, key, StringComparison.Ordinal)) continue;
                    _pool.RemoveAt(i);
                    if (DateTime.UtcNow.Ticks - c.LastUsed > PoolIdleTicks || !PoolAlive(c)) { PoolClose(c); continue; }
                    return c;
                }
            }
            return null;
        }

        private static void PoolGive(UpConn c)
        {
            if (c == null) return;
            string cur = UpstreamIp();
            if (c.Ip.Length > 0 && !string.Equals(c.Ip, cur, StringComparison.Ordinal))
            {
                PoolClose(c);
                return;
            }
            c.LastUsed = DateTime.UtcNow.Ticks;
            lock (_poolLock)
            {
                if (_running && _pool.Count < PoolMax) { _pool.Add(c); return; }
            }
            PoolClose(c);
        }

        private static void PoolClear()
        {
            lock (_poolLock)
            {
                foreach (var c in _pool) PoolClose(c);
                _pool.Clear();
            }
        }

        /// <summary>取一条到上游的连接：优先复用池内的，否则按优选 IP 新建（失败回落 DNS）。</summary>
        private static UpConn UpstreamConn(string upHost)
        {
            return UpstreamConn(upHost, true);
        }

        private static UpConn UpstreamConn(string upHost, bool allowPool)
        {
            IpReload(false);
            IpRetryIfDue();
            var ip = UpstreamIp();
            var key = upHost + "|" + ip;
            if (allowPool)
            {
                var pooled = PoolTake(key);
                if (pooled != null) { pooled.Reused = true; return pooled; }
            }

            Exception last = null;
            var tried = new List<string>();
            for (int round = 0; round < 4; round++)
            {
                ip = UpstreamIp();
                if (ip.Length > 0 && tried.Contains(ip)) break;
                if (ip.Length == 0)
                {
                    // 没有可用 IP：直接走 DNS
                    UpConn dns;
                    Exception derr;
                    dns = DialOne(upHost, upHost, 8000, out derr);
                    if (dns != null)
                    {
                        dns.Key = upHost + "|";
                        dns.Ip = "";
                        return dns;
                    }
                    throw derr ?? new Exception("无法连接上游 " + upHost);
                }
                tried.Add(ip);
                string hedge = IpNext(ip);
                if (hedge.Length > 0) tried.Add(hedge);
                if (!IpVerified(ip) && IpClaimVerify(ip))
                {
                    // 换个 IP 第一次用时，先用独立连接确认它真能取到 GitHub 内容
                    if (VerifyGitHub(upHost, ip))
                    {
                        IpMarkVerified(ip);
                    }
                    else
                    {
                        IpUnclaimVerify(ip);
                        IpFail(ip, "GitHub 校验未通过");
                        last = new Exception("GitHub 校验未通过 " + ip);
                        continue;
                    }
                }
                string usedIp;
                var nc = DialHedged(upHost, ip, hedge, out usedIp, out last);
                if (nc != null)
                {
                    nc.Key = upHost + "|" + usedIp;
                    nc.Ip = usedIp;
                    if (!string.Equals(usedIp, ip, StringComparison.Ordinal))
                        IpFail(ip, "1 秒没连上");
                    return nc;
                }
                IpFail(ip, last != null ? last.Message : "连接失败");
            }
            throw last != null ? last : new Exception("无法连接上游 " + upHost);
        }

        /// <summary>当前 IP 之后的下一个候选，用来抢连。</summary>
        private static string IpNext(string ip)
        {
            lock (_ipLock)
            {
                int i = _ipList.IndexOf(ip);
                return (i >= 0 && i + 1 < _ipList.Count) ? _ipList[i + 1] : "";
            }
        }

        // ---- IP 可用性校验 ----
        // 只证明「能连上、TLS 正常」不够：边缘 IP 可能连得上却取不到 GitHub 内容。
        // 每个 IP 第一次用到时，先走 worker 拉一次 github.com/robots.txt，通过才放行。
        private static readonly HashSet<string> _ipVerified = new HashSet<string>();
        private static readonly HashSet<string> _ipVerifying = new HashSet<string>();

        private static bool IpVerified(string ip)
        {
            lock (_ipLock) return _ipVerified.Contains(ip);
        }

        /// <summary>认领校验：同一个 IP 只让一个线程去校验，其它线程直接放行不等。</summary>
        private static bool IpClaimVerify(string ip)
        {
            lock (_ipLock)
            {
                if (_ipVerified.Contains(ip)) return false;
                return _ipVerifying.Add(ip);
            }
        }

        private static void IpMarkVerified(string ip)
        {
            lock (_ipLock)
            {
                _ipVerifying.Remove(ip);
                _ipVerified.Add(ip);
            }
        }

        private static void IpUnclaimVerify(string ip)
        {
            lock (_ipLock) _ipVerifying.Remove(ip);
        }

        /// <summary>校验走 worker 的哪个地址：取配置里的「GitHub 校验路径」，转成 worker 的 /https://host/path 形式。</summary>
        private static string VerifyTarget()
        {
            string raw = _cfg != null ? _cfg.Str("githubCheckPath", "").Trim() : "";
            if (raw.Length == 0) raw = "https://api.github.com/rate_limit";
            if (raw.StartsWith("/"))
            {
                string ph = _cfg != null ? _cfg.Str("probeHost", "").Trim() : "";
                raw = "https://" + (ph.Length > 0 ? ph : "github.com") + raw;
            }
            else if (!raw.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                     !raw.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                raw = "https://github.com/" + raw.TrimStart('/');
            }
            return "/" + raw;
        }

        private static bool VerifyGitHub(string upHost, string ip)
        {
            string error;
            return VerifyGitHub(upHost, ip, out error);
        }

        private static bool VerifyGitHub(string upHost, string ip, out string error)
        {
            error = "";
            UpConn nc = null;
            string target = VerifyTarget();
            try
            {
                Exception derr;
                nc = DialOne(upHost, ip, 3000, out derr);
                if (nc == null)
                {
                    error = derr != null ? derr.Message : "连接超时";
                    if (_log != null) _log.Write("[webproxy] IP " + ip + " 校验连不上: " + error);
                    return false;
                }
                nc.Ssl.ReadTimeout = 6000;
                nc.Ssl.WriteTimeout = 20000;
                var req = Encoding.ASCII.GetBytes(
                    "GET " + target + " HTTP/1.1\r\nHost: " + upHost +
                    "\r\nUser-Agent: cfip-client\r\nAccept: */*\r\nAccept-Encoding: identity" +
                    "\r\nConnection: close\r\n\r\n");
                nc.Ssl.Write(req, 0, req.Length);
                nc.Ssl.Flush();
                var head = ReadHeaders(nc.Ssl, 16384);
                if (head == null)
                {
                    error = "无响应";
                    if (_log != null) _log.Write("[webproxy] IP " + ip + " 校验无响应，换下一个");
                    return false;
                }
                var m = Regex.Match(Encoding.ASCII.GetString(head), "^HTTP/[\\d.]+\\s+(?<c>\\d{3})");
                if (!m.Success)
                {
                    error = "响应格式异常";
                    return false;
                }
                int code = int.Parse(m.Groups["c"].Value);
                bool ok = code >= 200 && code < 400;
                if (!ok) error = "HTTP " + code;
                if (_log != null)
                    _log.Write("[webproxy] IP " + ip + " GitHub 校验 " + code + "（" + target.TrimStart('/') + "）" +
                               (ok ? "，通过" : "，未通过"));
                return ok;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                if (_log != null) _log.Write("[webproxy] IP " + ip + " GitHub 校验异常: " + ex.Message);
                return false;
            }
            finally
            {
                if (nc != null) PoolClose(nc);
            }
        }

        /// <summary>拨号 + TLS 握手（SNI/证书按域名）。失败返回 null。</summary>
        private static UpConn FinishDial(string upHost, TcpClient tcp, IAsyncResult ar, out Exception err)
        {
            err = null;
            var nc = new UpConn();
            nc.Tcp = tcp;
            try
            {
                nc.Tcp.EndConnect(ar);
                nc.Ssl = new SslStream(nc.Tcp.GetStream(), false);
                nc.Ssl.ReadTimeout = 20000;
                nc.Ssl.WriteTimeout = 120000;
                // TLS 握手也设上限：TCP 通但握手无响应的 IP（半死不活）不能拖住整个请求
                var tls = nc.Ssl.BeginAuthenticateAsClient(upHost, null, null);
                if (!tls.AsyncWaitHandle.WaitOne(3000))
                {
                    err = new TimeoutException("TLS 握手超时 " + upHost);
                    PoolClose(nc);
                    return null;
                }
                nc.Ssl.EndAuthenticateAsClient(tls);   // SNI 与证书校验都用域名
                return nc;
            }
            catch (Exception ex)
            {
                err = ex;
                PoolClose(nc);
                return null;
            }
        }

        private static UpConn DialOne(string upHost, string dial, int timeoutMs, out Exception err)
        {
            err = null;
            var tcp = new TcpClient();
            tcp.ReceiveTimeout = 30000;
            tcp.SendTimeout = 120000;
            var ar = tcp.BeginConnect(dial, 443, null, null);
            if (!ar.AsyncWaitHandle.WaitOne(timeoutMs))
            {
                try { tcp.Close(); } catch { }
                err = new TimeoutException("连接上游超时 " + dial + ":443");
                return null;
            }
            return FinishDial(upHost, tcp, ar, out err);
        }

        /// <summary>
        /// 优先 IP 拨号：主 IP 1 秒没连上就同时去拨列表里的下一个，谁先连上就用谁，
        /// 避免一个坏 IP 把第一条请求拖满超时。
        /// </summary>
        private static UpConn DialHedged(string upHost, string ip, string hedge, out string usedIp, out Exception err)
        {
            usedIp = "";
            err = null;
            var a = new TcpClient();
            a.ReceiveTimeout = 30000;
            a.SendTimeout = 120000;
            var arA = a.BeginConnect(ip, 443, null, null);
            TcpClient b = null;
            IAsyncResult arB = null;
            long t0 = Environment.TickCount;
            bool doneA = false, doneB = false;
            try
            {
                while (true)
                {
                    doneA = arA.AsyncWaitHandle.WaitOne(0);
                    if (arB != null) doneB = arB.AsyncWaitHandle.WaitOne(0);
                    if (doneA || doneB) break;
                    long el = Environment.TickCount - t0;
                    if (arB == null && hedge.Length > 0 && el >= 1000)
                    {
                        b = new TcpClient();
                        b.ReceiveTimeout = 30000;
                        b.SendTimeout = 120000;
                        arB = b.BeginConnect(hedge, 443, null, null);
                    }
                    if (el >= 2200) break;
                    Thread.Sleep(10);
                }
                if (doneA)
                {
                    var na = FinishDial(upHost, a, arA, out err);
                    if (na != null)
                    {
                        usedIp = ip;
                        a = null;
                        return na;
                    }
                }
                // 主 IP 连上了但 TLS 不通：别再等它，立刻补拨备用
                if (arB == null && hedge.Length > 0)
                {
                    b = new TcpClient();
                    b.ReceiveTimeout = 30000;
                    b.SendTimeout = 120000;
                    arB = b.BeginConnect(hedge, 443, null, null);
                }
                if (arB != null && arB.AsyncWaitHandle.WaitOne(2000))
                {
                    var nb = FinishDial(upHost, b, arB, out err);
                    if (nb != null)
                    {
                        usedIp = hedge;
                        b = null;
                        return nb;
                    }
                }
                if (err == null) err = new TimeoutException("连接上游超时 " + ip + ":443");
                return null;
            }
            finally
            {
                try { if (a != null) a.Close(); } catch { }
                try { if (b != null) b.Close(); } catch { }
            }
        }

        private static string ReadLineCrLf(Stream s)
        {
            var ms = new MemoryStream();
            while (ms.Length < 8192)
            {
                int b = s.ReadByte();
                if (b < 0) return null;
                if (b == '\n')
                {
                    var arr = ms.ToArray();
                    int len = arr.Length;
                    if (len > 0 && arr[len - 1] == '\r') len--;
                    return Encoding.ASCII.GetString(arr, 0, len);
                }
                ms.WriteByte((byte)b);
            }
            return null;
        }

        private static void AddSnip(StringBuilder snip, byte[] buf, int n, bool want)
        {
            if (!want || snip == null || snip.Length >= 200) return;
            for (int i = 0; i < n && snip.Length < 200; i++)
            {
                char ch = (char)buf[i];
                if (ch == '\r' || ch == '\n' || ch == '\t')
                {
                    if (snip.Length > 0 && snip[snip.Length - 1] != ' ') snip.Append(' ');
                }
                else if (ch >= 0x20 && ch < 0x7F) snip.Append(ch);
                else if (ch >= 0x80) snip.Append('?');
            }
        }

        /// <summary>原样转发 chunked 分帧（浏览器或上游自己解析），返回 false 表示流已断。</summary>
        private static bool RelayChunked(Stream src, Stream dst, ref long logBytes, StringBuilder snip, bool wantBody)
        {
            var buf = new byte[65536];
            while (true)
            {
                var line = ReadLineCrLf(src);
                if (line == null) return false;
                var szHex = line.Trim();
                int semi = szHex.IndexOf(';');
                if (semi > 0) szHex = szHex.Substring(0, semi);
                int size;
                if (!int.TryParse(szHex, System.Globalization.NumberStyles.HexNumber, null, out size)) return false;
                var lb = Encoding.ASCII.GetBytes(line + "\r\n");
                dst.Write(lb, 0, lb.Length);
                dst.Flush();
                if (size > 0)
                {
                    int left = size;
                    while (left > 0)
                    {
                        int n = src.Read(buf, 0, Math.Min(buf.Length, left));
                        if (n <= 0) return false;
                        dst.Write(buf, 0, n);
                        dst.Flush();
                        left -= n;
                        logBytes += n;
                        Interlocked.Add(ref TotalBytes, n);
                        AddSnip(snip, buf, n, wantBody);
                    }
                    var crlf = new byte[2];
                    ReadFull(src, crlf, 2);
                    dst.Write(crlf, 0, 2);
                    dst.Flush();
                    continue;
                }
                // 末尾 chunk：后面跟 trailer，读到空行为止
                while (true)
                {
                    var tl = ReadLineCrLf(src);
                    if (tl == null) return false;
                    var tb = Encoding.ASCII.GetBytes(tl + "\r\n");
                    dst.Write(tb, 0, tb.Length);
                    if (tl.Length == 0) break;
                }
                dst.Flush();
                return true;
            }
        }

        /// <summary>
        /// 按上游头部的 framing 精确搬运响应体，返回 true 表示连接边界干净、可以放回池里复用。
        /// </summary>
        private static bool CopyBody(Stream src, Stream dst, string headText, ref long logBytes, StringBuilder snip, bool wantBody, bool noBody)
        {
            if (noBody) return true;   // HEAD：有 Content-Length 但没有实体，不能等
            int status = 0;
            var sm = Regex.Match(headText ?? "", "^HTTP/[\\d.]+\\s+(?<c>\\d{3})");
            if (sm.Success) int.TryParse(sm.Groups["c"].Value, out status);
            if (status == 204 || status == 304 || (status >= 100 && status < 200)) return true;

            string te = null, clv = null, conn = null;
            var lines = (headText ?? "").Split(new[] { "\r\n" }, StringSplitOptions.None);
            for (int i = 1; i < lines.Length; i++)
            {
                int c = lines[i].IndexOf(':');
                if (c <= 0) continue;
                var name = lines[i].Substring(0, c).Trim();
                var val = lines[i].Substring(c + 1).Trim();
                if (name.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase)) te = val;
                else if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)) clv = val;
                else if (name.Equals("Connection", StringComparison.OrdinalIgnoreCase)) conn = val;
            }
            bool keepAlive = !(te == null && conn != null && conn.IndexOf("close", StringComparison.OrdinalIgnoreCase) >= 0);

            if (te != null && te.IndexOf("chunked", StringComparison.OrdinalIgnoreCase) >= 0)
                return RelayChunked(src, dst, ref logBytes, snip, wantBody);

            long len;
            if (clv != null && long.TryParse(clv, out len) && len >= 0)
            {
                var buf = new byte[65536];
                long left = len;
                while (left > 0)
                {
                    int n = src.Read(buf, 0, (int)Math.Min(buf.Length, left));
                    if (n <= 0) return false;
                    dst.Write(buf, 0, n);
                    dst.Flush();
                    left -= n;
                    logBytes += n;
                    Interlocked.Add(ref TotalBytes, n);
                    AddSnip(snip, buf, n, wantBody);
                }
                return keepAlive;
            }

            // 既没有 Content-Length 也没有 chunked：只能读到 EOF，连接肯定不能复用
            var buf2 = new byte[65536];
            int m2;
            while ((m2 = src.Read(buf2, 0, buf2.Length)) > 0)
            {
                dst.Write(buf2, 0, m2);
                dst.Flush();
                logBytes += m2;
                Interlocked.Add(ref TotalBytes, m2);
                AddSnip(snip, buf2, m2, wantBody);
            }
            return false;
        }

        public static string Mode(Config cfg)
        {
            var m = (cfg.Str("githubWebProxyMode", "proxy") ?? "").Trim().ToLowerInvariant();
            if (m != "hosts" && m != "both") m = "proxy";
            return m;
        }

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
                    _proxyPort = cfg.Int("githubProxyPort", 8080);
                    _proxyListener = new TcpListener(IPAddress.Loopback, _proxyPort);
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

                _hostsMode = Mode(cfg) != "proxy";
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
                {
                    _sysProxySet = SystemProxy.Apply(cfg, log);
                }
                else
                {
                    SystemProxy.ClearIfOurs(cfg, log);
                    _sysProxySet = false;
                }

                if (GitProxySetup.Enabled(cfg)) GitProxySetup.Enable(cfg, log);

                log.Write("[webproxy] 已启动 127.0.0.1:" + cfg.Int("githubWebProxyPort", 443) +
                          "（模式 " + Mode(cfg) + "，系统代理 127.0.0.1:" + _proxyPort + "）-> " + Upstream(cfg));
                IpReload(true);
                var upIp = UpstreamIp();
                int ipTotal;
                lock (_ipLock) ipTotal = _ipList.Count;
                log.Write("[webproxy] 上游" + (upIp.Length > 0
                    ? "使用优选 IP " + upIp + "（候选 " + ipTotal + " 个，请求失败自动切换；SNI/证书仍按域名校验）"
                    : "按 DNS 解析（本地还没有测速结果）"));
                return true;
            }
        }

        public static void Stop(Config cfg, Logger log)
        {
            lock (Sync)
            {
                if (!_running) return;
                _running = false;
                PoolClear();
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

        // ---- 熔断：某域名连续失败后，冷却期内直接走链式代理（不再经 Worker 中转） ----
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> _brkFails =
            new System.Collections.Concurrent.ConcurrentDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, long> _brkUntil =
            new System.Collections.Concurrent.ConcurrentDictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        internal static bool BreakerOpen(Config cfg, string host)
        {
            if (cfg == null || !cfg.Bool("githubChainBreaker", true)) return false;
            if (string.IsNullOrEmpty(host)) return false;
            long until;
            if (!_brkUntil.TryGetValue(host, out until)) return false;
            if (until > DateTime.UtcNow.Ticks) return true;
            int dummy;
            _brkUntil.TryRemove(host, out until);
            _brkFails.TryRemove(host, out dummy);
            return false;
        }

        internal static void BreakerNote(Config cfg, string host, string status)
        {
            try
            {
                if (cfg == null || string.IsNullOrEmpty(host)) return;
                if (!cfg.Bool("githubChainBreaker", true)) return;
                // 只有 429 与真正的连接类错误算失败证据；上游超时、浏览器主动断开、5xx 都不算
                bool bad = status == "ERR" || status == "429";
                if (!bad)
                {
                    int prev;
                    if (_brkFails.TryRemove(host, out prev))
                    {
                        long u;
                        if (_brkUntil.TryRemove(host, out u) && _log != null)
                            _log.Write("[breaker] " + host + " 已恢复，取消熔断");
                    }
                    return;
                }
                int n = _brkFails.AddOrUpdate(host, 1, delegate(string k, int v) { return v + 1; });
                int limit = Math.Max(1, cfg.Int("githubChainBreakerFails", 2));
                if (n < limit) return;
                int secs = Math.Max(30, cfg.Int("githubChainBreakerSeconds", 300));
                _brkUntil[host] = DateTime.UtcNow.AddSeconds(secs).Ticks;
                _brkFails[host] = 0;
                if (_log != null)
                    _log.Write("[breaker] " + host + " 连续失败 " + n + " 次（" + status + "），接下来 " + secs + " 秒直接走链式代理");
            }
            catch { }
        }

        private static bool TryChainTunnel(string chain, string host, int port, Stream client, out long bytes)
        {
            bytes = 0;
            bool socks;
            string chHost;
            int chPort;
            ParseChain(chain, out socks, out chHost, out chPort);
            var ct = new TcpClient();
            ct.ReceiveTimeout = 4000;
            ct.SendTimeout = 4000;
            try
            {
                var conn = ct.ConnectAsync(chHost, chPort);
                if (!conn.Wait(4000)) { try { ct.Close(); } catch { } return false; }
                var cs = ct.GetStream();
                if (socks)
                {
                    Socks5Connect(cs, host, port);
                }
                else
                {
                    var creq = Encoding.ASCII.GetBytes("CONNECT " + host + ":" + port + " HTTP/1.1\r\nHost: " + host + ":" + port + "\r\n\r\n");
                    cs.Write(creq, 0, creq.Length);
                    cs.Flush();
                    var cresp = ReadHeaders(cs, 8192);
                    string rline = cresp == null ? "" : Encoding.ASCII.GetString(cresp);
                    if (rline.IndexOf(" 200") < 0) { try { ct.Close(); } catch { } return false; }
                }
                ct.ReceiveTimeout = 0;
                ct.SendTimeout = 0;
                bytes = Tunnel(client, cs);
                try { ct.Close(); } catch { }
                return true;
            }
            catch
            {
                try { ct.Close(); } catch { }
                return false;
            }
        }

        internal static void BreakerReset(Config cfg, string host, string why)
        {
            try
            {
                if (cfg == null || string.IsNullOrEmpty(host)) return;
                long u;
                int n;
                bool had = _brkUntil.TryRemove(host, out u) | _brkFails.TryRemove(host, out n);
                if (had && _log != null) _log.Write("[breaker] " + host + " 取消熔断" + (why.Length > 0 ? "（" + why + "）" : ""));
            }
            catch { }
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

                    if (!logMethod.Equals("CONNECT", StringComparison.OrdinalIgnoreCase))
                    {
                        // 固定系统代理时普通 HTTP 请求也会进到这里：原样转给链式代理
                        string httpChain = _cfg == null ? "" : _cfg.Str("githubChainProxy", "").Trim();
                        bool chSocks;
                        string chHost;
                        int chPort;
                        ParseChain(httpChain, out chSocks, out chHost, out chPort);
                        if (httpChain.Length > 0 && !chSocks)
                        {
                            logHost = HostOfTarget(logTarget);
                            var hc = new TcpClient();
                            hc.ReceiveTimeout = 30000;
                            hc.SendTimeout = 30000;
                            hc.Connect(chHost, chPort);
                            var hs = hc.GetStream();
                            hs.Write(headBytes, 0, headBytes.Length);
                            hs.Flush();
                            logStatus = "CHN";
                            logBytes += Tunnel(stream, hs);
                            try { hc.Close(); } catch { }
                            return;
                        }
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
                    string chainAll = _cfg == null ? "" : _cfg.Str("githubChainProxy", "").Trim();
                    if (Covers(_cfg, host) && chainAll.Length > 0 && BreakerOpen(_cfg, host))
                    {
                        stream.Write(ok, 0, ok.Length);
                        stream.Flush();
                        long brkBytes;
                        if (TryChainTunnel(chainAll, host, port, stream, out brkBytes))
                        {
                            logStatus = "BRK";
                            logBytes += brkBytes;
                            if (brkBytes <= 0)
                            {
                                BreakerReset(_cfg, host, "链式代理无数据");
                                if (_log != null) _log.Write("[breaker] " + host + " 链式代理无数据返回，取消熔断，下次改走 Worker");
                            }
                            else if (_log != null)
                            {
                                _log.Write("[breaker] " + host + " 熔断中，本次直接走链式代理");
                            }
                            return;
                        }
                        BreakerReset(_cfg, host, "链式代理连接失败");
                        if (_log != null) _log.Write("[breaker] " + host + " 熔断兜底失败，取消熔断，改走 Worker");
                    }
                    if (!Covers(_cfg, host))
                    {
                        stream.Write(ok, 0, ok.Length);
                        stream.Flush();
                        string chain = _cfg == null ? "" : _cfg.Str("githubChainProxy", "").Trim();
                        if (chain.Length > 0)
                        {
                            bool socks;
                            string chHost;
                            int chPort;
                            ParseChain(chain, out socks, out chHost, out chPort);
                            var ct = new TcpClient();
                            ct.ReceiveTimeout = 20000;
                            ct.SendTimeout = 20000;
                            ct.Connect(chHost, chPort);
                            var cs = ct.GetStream();
                            if (socks)
                            {
                                Socks5Connect(cs, host, port);
                            }
                            else
                            {
                                var creq = Encoding.ASCII.GetBytes("CONNECT " + host + ":" + port + " HTTP/1.1\r\nHost: " + host + ":" + port + "\r\n\r\n");
                                cs.Write(creq, 0, creq.Length);
                                cs.Flush();
                                var cresp = ReadHeaders(cs, 8192);
                                string rline = cresp == null ? "" : Encoding.ASCII.GetString(cresp);
                                if (rline.IndexOf(" 200") < 0)
                                {
                                    try { ct.Close(); } catch { }
                                    string first = rline.Length > 0 ? rline.Split('\n')[0].Trim() : "无响应";
                                    throw new Exception("链式代理拒绝 CONNECT " + chHost + ":" + chPort + " -> " + host + "  " + first);
                                }
                            }
                            logStatus = "CHN";
                            Tunnel(stream, cs);
                            try { ct.Close(); } catch { }
                        }
                        else
                        {
                            using (var up = new TcpClient())
                            {
                                up.Connect(host, port);
                                logStatus = "TUN";
                                Tunnel(stream, up.GetStream());
                            }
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
                logStatus = Classify(ex);
                FailLog(ex, logHost, logTarget);
            }
            finally
            {
                Interlocked.Decrement(ref _active);
                sw.Stop();
                Report(logMethod, logHost, logTarget, logStatus, logBytes, sw);
                if (logStatus != "TUN" && logStatus != "CHN" && logStatus != "BRK")
                    BreakerNote(_cfg, logHost, logStatus);
            }
        }

        // 区分「超时/客户端主动断开」与真正的连接失败：前者不能当熔断证据
        private static string Classify(Exception ex)
        {
            bool abort = false;
            for (var e = ex; e != null; e = e.InnerException)
            {
                var se = e as System.Net.Sockets.SocketException;
                if (se != null)
                {
                    if (se.SocketErrorCode == SocketError.TimedOut) return "TIMEOUT";
                    if (se.SocketErrorCode == SocketError.ConnectionAborted ||
                        se.SocketErrorCode == SocketError.ConnectionReset) abort = true;
                }
                if (e is TimeoutException) return "TIMEOUT";
            }
            return abort ? "ABORT" : "ERR";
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
            bool reqChunked = false;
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
                if (name.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase) &&
                    val.IndexOf("chunked", StringComparison.OrdinalIgnoreCase) >= 0) reqChunked = true;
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
            sb.Append("Connection: keep-alive\r\n\r\n");

            var outHead = Encoding.ASCII.GetBytes(sb.ToString());
            for (int attempt = 0; attempt < 3; attempt++)
            {
                string retryWhy = null;
                var conn = UpstreamConn(upHost);
                bool reuse = false;
                try
                {
                    var ns = conn.Ssl;
                    byte[] resHeadBytes = null;
                    long ttfbMs = 0;
                    for (int h = 0; h < 2 && resHeadBytes == null; h++)
                    {
                        ns = conn.Ssl;
                        ns.ReadTimeout = 20000;   // 首字节上限，别让浏览器陪着等 120s
                        ns.Write(outHead, 0, outHead.Length);
                        if (reqChunked)
                        {
                            long dummy = 0;
                            RelayChunked(ssl, ns, ref dummy, null, false);
                        }
                        else if (body != null && body.Length > 0)
                        {
                            ns.Write(body, 0, body.Length);
                        }
                        ns.Flush();

                        var headSw = System.Diagnostics.Stopwatch.StartNew();
                        resHeadBytes = ReadHeaders(ns, 65536);
                        ttfbMs = headSw.ElapsedMilliseconds;
                        if (resHeadBytes != null) break;

                        // 20 秒没拿到响应头：复用的连接被对端关了，或这个上游 IP 不通
                        bool stale = conn.Reused;
                        string badIp = conn.Ip;
                        PoolClose(conn);
                        bool idem = !reqChunked &&
                            (method.Equals("GET", StringComparison.OrdinalIgnoreCase) ||
                             method.Equals("HEAD", StringComparison.OrdinalIgnoreCase));
                        if (!stale)
                        {
                            if (badIp.Length == 0 || !idem) break;
                            IpFail(badIp, "20 秒无响应");
                        }
                        if (h == 1 || reqChunked) break;
                        conn = UpstreamConn(upHost, false);
                    }
                    if (resHeadBytes == null) return;
                    var resHeadText = Encoding.ASCII.GetString(resHeadBytes);
                    var stm = Regex.Match(resHeadText, "^HTTP/[\\d.]+\\s+(?<c>\\d{3})");
                    if (stm.Success) logStatus = stm.Groups["c"].Value;
                    int code = 0;
                    if (stm.Success) int.TryParse(logStatus, out code);
                    bool retryable = stm.Success &&
                        (logStatus == "403" || logStatus == "429" || logStatus == "502" || logStatus == "503");
                    if (retryable && !reqChunked && attempt < 2)
                    {
                        retryWhy = logStatus;
                    }
                    else
                    {
                        if (retryable && conn.Ip.Length > 0)
                            IpFail(conn.Ip, "HTTP " + logStatus);
                        else if (stm.Success && conn.Ip.Length > 0)
                            NoteUpstreamTtfb(conn.Ip, code, ttfbMs, _log);
                        if (logStatus == "101")
                        {
                            // WebSocket 握手成功：头部原样回传（必须保留 Upgrade/Connection），之后双向直通
                            if (_log != null) _log.Write("[webproxy][dbg] websocket 已升级 target=" + target);
                            ssl.Write(resHeadBytes, 0, resHeadBytes.Length);
                            ssl.Flush();
                            Tunnel(ssl, ns);
                            return;
                        }
                        if (_log != null && forward.ToString().IndexOf("Upgrade: websocket", StringComparison.OrdinalIgnoreCase) >= 0)
                            _log.Write("[webproxy] websocket 升级失败 " + logStatus + "  target=" + target);
                        var resOut = Encoding.ASCII.GetBytes(RewriteResponse(resHeadText, host));
                        ssl.Write(resOut, 0, resOut.Length);
                        ssl.Flush();

                        bool wantBody = code >= 500 || code == 429;
                        var snip = new StringBuilder();
                        ns.ReadTimeout = 120000;
                        long bytesBefore = logBytes;
                        var bodySw = System.Diagnostics.Stopwatch.StartNew();
                        reuse = CopyBody(ns, ssl, resHeadText, ref logBytes, snip, wantBody,
                            method.Equals("HEAD", StringComparison.OrdinalIgnoreCase));
                        bodySw.Stop();
                        if (conn.Ip.Length > 0)
                            NoteUpstreamBody(conn.Ip, code, bodySw.ElapsedMilliseconds, logBytes - bytesBefore, _log);
                        if (wantBody && snip.Length > 0 && _log != null)
                            _log.Write("[webproxy] " + logStatus + " 响应体: " + snip.ToString().Trim() + "  target=" + target);
                    }
                }
                catch
                {
                    reuse = false;
                    throw;
                }
                finally
                {
                    if (reuse) PoolGive(conn); else PoolClose(conn);
                }
                if (retryWhy == null) return;
                if (conn.Ip.Length > 0) IpFail(conn.Ip, "HTTP " + retryWhy);
                if (_log != null)
                    _log.Write("[webproxy] 上游 " + retryWhy + "，切换 IP 后重试第 " + (attempt + 2) + " 次: " + logHost + logTarget);
                Thread.Sleep(400);
            }
        }

        private static void ParseChain(string chain, out bool socks, out string host, out int port)
        {
            socks = false;
            string s = (chain ?? "").Trim();
            int sep = s.IndexOf("://");
            if (sep > 0)
            {
                string scheme = s.Substring(0, sep).ToLowerInvariant();
                if (scheme.StartsWith("socks")) socks = true;
                s = s.Substring(sep + 3);
            }
            int slash = s.IndexOf('/');
            if (slash >= 0) s = s.Substring(0, slash);
            int at = s.LastIndexOf('@');
            if (at >= 0) s = s.Substring(at + 1);
            host = s.Trim();
            port = socks ? 1080 : 8080;
            int colon = s.LastIndexOf(':');
            if (colon > 0 && s.IndexOf(']') < colon)
            {
                string p = s.Substring(colon + 1).Trim();
                int tmp;
                if (int.TryParse(p, out tmp) && tmp > 0 && tmp < 65536) port = tmp;
                host = s.Substring(0, colon).Trim().Trim('[', ']');
            }
        }

        // 从绝对 URI（http://host:port/path）里取 host:port，仅用于日志
        private static string HostOfTarget(string target)
        {
            int i = target.IndexOf("://");
            if (i < 0) return target;
            int s = i + 3;
            int e = target.IndexOfAny(new[] { '/', '?', '#' }, s);
            string h = e < 0 ? target.Substring(s) : target.Substring(s, e - s);
            int at = h.LastIndexOf('@');
            if (at >= 0) h = h.Substring(at + 1);
            return h;
        }

        private static void Socks5Connect(NetworkStream s, string host, int port)
        {
            s.Write(new byte[] { 5, 1, 0 }, 0, 3);
            s.Flush();
            var buf = new byte[2];
            ReadFull(s, buf, 2);
            if (buf[0] != 5 || buf[1] != 0) throw new Exception("SOCKS5 协商失败（方法=" + buf[1] + "，可能需要账号密码）");
            var hostBytes = Encoding.ASCII.GetBytes(host);
            var req = new byte[7 + hostBytes.Length];
            req[0] = 5; req[1] = 1; req[2] = 0; req[3] = 3;
            req[4] = (byte)hostBytes.Length;
            Buffer.BlockCopy(hostBytes, 0, req, 5, hostBytes.Length);
            req[5 + hostBytes.Length] = (byte)(port >> 8);
            req[6 + hostBytes.Length] = (byte)(port & 0xFF);
            s.Write(req, 0, req.Length);
            s.Flush();
            var rep = new byte[4];
            ReadFull(s, rep, 4);
            if (rep[0] != 5 || rep[1] != 0) throw new Exception("SOCKS5 连接被拒绝（code=" + rep[1] + "）");
            int skip;
            if (rep[3] == 1) skip = 4 + 2;
            else if (rep[3] == 4) skip = 16 + 2;
            else
            {
                var lenb = new byte[1];
                ReadFull(s, lenb, 1);
                skip = lenb[0] + 2;
            }
            var rest = new byte[skip];
            ReadFull(s, rest, skip);
        }

        private static void ReadFull(Stream s, byte[] buf, int count)
        {
            int got = 0;
            while (got < count)
            {
                int n = s.Read(buf, got, count - got);
                if (n <= 0) throw new Exception("连接提前关闭（期望 " + count + " 字节，收到 " + got + "）");
                got += n;
            }
        }

        private static long Tunnel(Stream a, Stream b)
        {
            long totalOut = 0;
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
                    totalOut += n2;
                }
            }
            catch { }
            finally { try { a.Close(); } catch { } }
            return totalOut;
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
                    bool reqChunked = false;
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
                        if (name.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase) &&
                            val.IndexOf("chunked", StringComparison.OrdinalIgnoreCase) >= 0) reqChunked = true;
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
                    sb.Append("Connection: keep-alive\r\n\r\n");

                    for (int attempt = 0; attempt < 3; attempt++)
                    {
                        string retryWhy = null;
                        var conn = UpstreamConn(upHost);
                        bool reuse = false;
                        try
                        {
                            var ns = conn.Ssl;
                            ns.ReadTimeout = 20000;
                            var outHead = Encoding.ASCII.GetBytes(sb.ToString());
                            ns.Write(outHead, 0, outHead.Length);
                            if (body != null && body.Length > 0) ns.Write(body, 0, body.Length);
                            if (reqChunked)
                            {
                                long dummy = 0;
                                RelayChunked(ssl, ns, ref dummy, null, false);
                            }
                            ns.Flush();

                            var headSw = System.Diagnostics.Stopwatch.StartNew();
                            var resHeadBytes = ReadHeaders(ns, 65536);
                            long ttfbMs = headSw.ElapsedMilliseconds;
                            if (resHeadBytes == null)
                            {
                                if (!conn.Reused && conn.Ip.Length > 0 && !reqChunked)
                                IpFail(conn.Ip, "20 秒无响应");
                                return;
                            }
                            var resHeadText = Encoding.ASCII.GetString(resHeadBytes);
                            var stm = Regex.Match(resHeadText, "^HTTP/[\\d.]+\\s+(?<c>\\d{3})");
                            if (stm.Success) logStatus = stm.Groups["c"].Value;
                            int code = 0;
                            if (stm.Success) int.TryParse(logStatus, out code);
                            bool retryable = stm.Success &&
                                (logStatus == "403" || logStatus == "429" || logStatus == "502" || logStatus == "503");
                            if (retryable && !reqChunked && attempt < 2)
                            {
                                retryWhy = logStatus;
                            }
                            else
                            {
                                if (retryable && conn.Ip.Length > 0)
                                    IpFail(conn.Ip, "HTTP " + logStatus);
                                else if (stm.Success && conn.Ip.Length > 0)
                                    NoteUpstreamTtfb(conn.Ip, code, ttfbMs, _log);
                                if (logStatus == "403")
                                {
                                    var dbg = sb.ToString().Replace("\r\n", " | ");
                                    if (dbg.Length > 700) dbg = dbg.Substring(0, 700);
                                    _log.Write("[webproxy][dbg] 403 上游请求头: " + dbg);
                                }
                                if (logStatus == "101")
                                {
                                    // WebSocket 握手成功：头部原样回传，之后双向直通
                                    ssl.Write(resHeadBytes, 0, resHeadBytes.Length);
                                    ssl.Flush();
                                    Tunnel(ssl, ns);
                                    return;
                                }
                                var resOut = Encoding.ASCII.GetBytes(RewriteResponse(resHeadText, host));
                                ssl.Write(resOut, 0, resOut.Length);
                                ssl.Flush();

                                ns.ReadTimeout = 120000;
                                long bytesBefore = logBytes;
                                var bodySw = System.Diagnostics.Stopwatch.StartNew();
                                reuse = CopyBody(ns, ssl, resHeadText, ref logBytes, null, false,
                                    method.Equals("HEAD", StringComparison.OrdinalIgnoreCase));
                                bodySw.Stop();
                                if (conn.Ip.Length > 0)
                                    NoteUpstreamBody(conn.Ip, code, bodySw.ElapsedMilliseconds, logBytes - bytesBefore, _log);
                            }
                        }
                        catch
                        {
                            reuse = false;
                            throw;
                        }
                        finally
                        {
                            if (reuse) PoolGive(conn); else PoolClose(conn);
                        }
                        if (retryWhy == null) break;
                        if (conn.Ip.Length > 0) IpFail(conn.Ip, "HTTP " + retryWhy);
                        _log.Write("[webproxy] 上游 " + retryWhy + "，切换 IP 后重试第 " + (attempt + 2) + " 次: " + logHost + logTarget);
                        Thread.Sleep(400);
                    }
                }
            }
            catch (Exception ex)
            {
                logStatus = Classify(ex);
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

    /// <summary>Windows 系统代理（固定代理）：写 HKCU Internet Settings 的 ProxyServer + ProxyEnable。</summary>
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

        // 读取当前 ProxyEnable（0=未启用固定代理）
        public static int ProxyEnableValue()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RegPath, false))
                {
                    if (k == null) return -1;
                    object v = k.GetValue("ProxyEnable");
                    if (v == null) return 0;
                    return Convert.ToInt32(v);
                }
            }
            catch { return -1; }
        }

        // 系统代理是否已被完全释放
        public static bool Cleared()
        {
            return Current().Trim().Length == 0 && ProxyEnableValue() == 0;
        }

        public static string ProxyServer()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RegPath, false))
                {
                    if (k == null) return "";
                    var v = k.GetValue("ProxyServer") as string;
                    return v ?? "";
                }
            }
            catch { return ""; }
        }

        // 固定代理：清掉 PAC，ProxyServer 指向本地 8080，全部流量都走这里
        public static bool EnableFixed(int proxyPort, Logger log)
        {
            try
            {
                string server = "127.0.0.1:" + proxyPort;
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RegPath, true))
                {
                    if (k == null) return false;
                    k.DeleteValue("AutoConfigURL", false);
                    k.SetValue("ProxyServer", server, Microsoft.Win32.RegistryValueKind.String);
                    k.SetValue("ProxyOverride", "localhost;127.*;10.*;172.16.*;192.168.*;<local>", Microsoft.Win32.RegistryValueKind.String);
                    k.SetValue("ProxyEnable", 1, Microsoft.Win32.RegistryValueKind.DWord);
                }
                Notify();
                log.Write("[webproxy] 系统代理设为固定代理 " + server);
                return true;
            }
            catch (Exception ex) { log.Write("[webproxy] 设置固定代理失败: " + ex.Message); return false; }
        }

        // 当前系统代理是否已经是我们想要的设置
        public static bool Match(Config cfg)
        {
            int port = cfg.Int("githubProxyPort", 8080);
            return ProxyEnableValue() == 1 &&
                   string.Equals(ProxyServer().Trim(), "127.0.0.1:" + port, StringComparison.OrdinalIgnoreCase) &&
                   Current().Trim().Length == 0;
        }

        public static bool Apply(Config cfg, Logger log)
        {
            return EnableFixed(cfg.Int("githubProxyPort", 8080), log);
        }

        public static void Disable(Logger log)
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RegPath, true))
                {
                    if (k != null)
                    {
                        k.DeleteValue("AutoConfigURL", false);
                        var ps = k.GetValue("ProxyServer") as string;
                        if (ps != null && ps.Trim().StartsWith("127.0.0.1:", StringComparison.OrdinalIgnoreCase))
                            k.DeleteValue("ProxyServer", false);
                        k.SetValue("ProxyEnable", 0, Microsoft.Win32.RegistryValueKind.DWord);
                    }
                }
                Notify();
                log.Write("[webproxy] 系统代理已取消（AutoConfigURL / 固定代理 已清除）");
            }
            catch (Exception ex)
            {
                log.Write("[webproxy] 取消系统代理失败: " + ex.Message);
            }
        }

        // 只清理由本程序设置的代理，避免误删别人的配置
        public static void ClearIfOurs(Config cfg, Logger log)
        {
            try
            {
                int port = cfg.Int("githubProxyPort", 8080);
                bool isOurs = string.Equals(Current().Trim(), "http://127.0.0.1:" + port + "/proxy.pac", StringComparison.OrdinalIgnoreCase)
                              || string.Equals(ProxyServer().Trim(), "127.0.0.1:" + port, StringComparison.OrdinalIgnoreCase);
                if (!isOurs) return;
                Disable(log);
            }
            catch { }
        }
    }

    // 代理清理看门狗：主进程无论正常退出还是被强杀，都由这个子进程清理系统代理
    internal static class ProxyGuard
    {
        private const string MutexName = "Global\\cfip-client-guard";

        public static void Start(Config cfg, Logger log)
        {
            try
            {
                var psi = new ProcessStartInfo(Application.ExecutablePath,
                    "--proxy-guard " + Process.GetCurrentProcess().Id + " --port " + cfg.Int("githubProxyPort", 8080));
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                Process.Start(psi);
            }
            catch (Exception ex) { log.Write("[guard] 启动代理清理看门狗失败: " + ex.Message); }
        }

        public static int Run(int pid, int port, Logger log)
        {
            bool created;
            using (var only = new Mutex(true, MutexName, out created))
            {
                if (!created) return 0;   // 已有看门狗在守
                if (pid > 0)
                {
                    try { using (var p = Process.GetProcessById(pid)) p.WaitForExit(); }
                    catch { }
                }
                Thread.Sleep(800);
                int self = Process.GetCurrentProcess().Id;
                foreach (var p in Process.GetProcessesByName("cfip-client"))
                {
                    if (p.Id != self) return 0;   // 已有新实例接管，别动它的代理
                }
                string server = "127.0.0.1:" + port;
                bool ours = string.Equals(SystemProxy.ProxyServer().Trim(), server, StringComparison.OrdinalIgnoreCase)
                            || SystemProxy.Current().Trim().IndexOf(server, StringComparison.OrdinalIgnoreCase) >= 0;
                if (!ours) return 0;
                SystemProxy.Disable(log);
                log.Write("[guard] 程序已退出，系统代理已清理");
                return 0;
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
        private readonly ToolTip _gridTip = new ToolTip();
        private readonly Label _lblInfo = new Label();
        private readonly TextBox _txtLog = new TextBox();
        private readonly DataGridView _grid = new DataGridView();
        private readonly Button _btnProbe = new Button();
        private readonly CheckBox _chkProxy = new CheckBox();
        private readonly Label _lblPxSpeed = new Label();
        private readonly Label _lblPxConn = new Label();
        private readonly Label _lblPxTotal = new Label();
        private long _statLastTotal;
        private DateTime _statLastAt = DateTime.Now;
        private readonly Button _btnConfig = new Button();
        private readonly Button _btnLogs = new Button();
        private readonly Button _btnHosts = new Button();
        private readonly CheckBox _chkStartup = new CheckBox();
        private readonly System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer();
        private readonly NotifyIcon _tray = new NotifyIcon();
        private DateTime _nextRun = DateTime.MinValue;
        private bool _busy;
        private int _sysProxyTick;
        private bool _sysProxyYield;
        private bool _reallyExit;
        private int _speedGen;
        private RunResult _lastResult;
        private Font _boldFont;
        private string _markedIp = "";
        private int _gridMenuRow = -1;
        private string _ipLabelBase = "";
        private string _proxyIpWarn = "";
        private string _proxyWarnIp = "";
        private int _proxyVerifyGen;

        public MainForm(Config cfg, Logger log)
        {
            _cfg = cfg;
            _log = log;
            Text = "Cloudflare IP 优选客户端";
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96F, 96F);
            Width = 1240;
            Height = 940;
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            Font = new Font("Microsoft YaHei UI", 9f);
            Icon = AppIcon.Load();

            var top = new Panel { Dock = DockStyle.Top, Height = 134, Padding = new Padding(12, 8, 12, 8) };
            _lblState.Text = "状态: 待运行";
            _lblState.Font = new Font(Font.FontFamily, 10f, FontStyle.Bold);
            _lblState.AutoSize = true;
            _lblState.Location = new Point(12, 22);
            _lblNext.AutoSize = true;
            _lblNext.Location = new Point(12, 58);
            _lblIp.AutoSize = true;
            _lblIp.Location = new Point(12, 94);
            _lblInfo.AutoSize = true;
            _lblInfo.ForeColor = Color.DimGray;
            _lblInfo.Location = new Point(320, 58);
            top.Controls.Add(_lblState);
            top.Controls.Add(_lblNext);
            top.Controls.Add(_lblIp);
            top.Controls.Add(_lblInfo);

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 420, Padding = new Padding(12, 6, 12, 10) };

            var barWrap = new Panel { Dock = DockStyle.Top, Height = 46 };
            var bars = new FlowLayoutPanel
            {
                Dock = DockStyle.Left,
                WrapContents = false,
                AutoSize = true,
                Padding = new Padding(0)
            };
            var barRight = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                WrapContents = false,
                FlowDirection = FlowDirection.LeftToRight,
                Padding = new Padding(0, 8, 12, 0)
            };

            _btnProbe.Text = "检测";
            Ui.Fit(_btnProbe, 76);
            _btnConfig.Text = "配置";
            Ui.Fit(_btnConfig, 76);
            _btnLogs.Text = "打开日志";
            Ui.Fit(_btnLogs, 92);
            _btnHosts.Text = "Hosts";
            Ui.Fit(_btnHosts, 84);

            _chkStartup.Text = "开机启动";
            _chkStartup.AutoSize = true;
            _chkStartup.Margin = new Padding(6, 10, 12, 0);
            _chkStartup.Checked = StartupManager.IsEnabled();
            _chkStartup.Click += BtnStartupClick;

            _chkProxy.Text = "GitHub代理";
            _chkProxy.AutoSize = true;
            _chkProxy.Margin = new Padding(0, 10, 0, 0);
            _chkProxy.Checked = _cfg.Bool("githubWebProxy", false);
            _chkProxy.Click += BtnProxyClick;

            _btnProbe.Click += BtnProbeClick;
            _btnConfig.Click += delegate { OpenConfig(); };
            _btnLogs.Click += delegate { Process.Start("explorer.exe", Path.GetDirectoryName(_logPath())); };
            _btnHosts.Click += delegate { OpenHostsForm(); };

            bars.Controls.Add(_btnProbe);
            bars.Controls.Add(_btnConfig);
            bars.Controls.Add(_btnLogs);
            bars.Controls.Add(_btnHosts);
            bars.Controls.Add(_chkStartup);
            bars.Controls.Add(_chkProxy);

            _txtLog.Multiline = true;
                        _txtLog.ScrollBars = ScrollBars.Vertical;
            _txtLog.ReadOnly = true;
            _txtLog.Dock = DockStyle.Fill;
            _txtLog.BackColor = Color.FromArgb(250, 250, 250);
            _txtLog.Font = new Font("Consolas", 9f);
            _txtLog.BorderStyle = BorderStyle.FixedSingle;

            bottom.Controls.Add(_txtLog);
            SlimScroll.Attach(_txtLog);
            var pxFont = new Font("Consolas", 9f);
            _lblPxSpeed.AutoSize = true;
            _lblPxSpeed.Font = pxFont;
            _lblPxSpeed.Margin = new Padding(16, 6, 0, 0);
            _lblPxSpeed.Text = "速度 0 B/s";
            _lblPxConn.AutoSize = true;
            _lblPxConn.Font = pxFont;
            _lblPxConn.Margin = new Padding(16, 6, 0, 0);
            _lblPxConn.Text = "连接 0";
            _lblPxTotal.AutoSize = true;
            _lblPxTotal.Font = pxFont;
            _lblPxTotal.Margin = new Padding(16, 6, 0, 0);
            _lblPxTotal.Text = "总计 0 B";
            _lblPxSpeed.Visible = false;
            _lblPxConn.Visible = false;
            _lblPxTotal.Visible = false;
            barRight.Controls.Add(_lblPxSpeed);
            barRight.Controls.Add(_lblPxConn);
            barRight.Controls.Add(_lblPxTotal);
            barWrap.Controls.Add(barRight);
            barWrap.Controls.Add(bars);
            bottom.Controls.Add(barWrap);
            barWrap.Height = Math.Max(46, bars.PreferredSize.Height + 8);
            bars.SizeChanged += delegate { barWrap.Height = Math.Max(46, bars.PreferredSize.Height + 8); };

            _grid.Dock = DockStyle.Fill;
            _grid.ReadOnly = true;
            _grid.AllowUserToAddRows = false;
            _grid.AllowUserToResizeColumns = false;
            _grid.AllowUserToResizeRows = false;
            _grid.RowHeadersWidthSizeMode = DataGridViewRowHeadersWidthSizeMode.DisableResizing;
            _grid.RowHeadersVisible = false;
            _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            _grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
            _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            _grid.BackgroundColor = Color.White;
            _grid.BorderStyle = BorderStyle.None;
            _grid.Columns.Add("idx", "序号");
            _grid.Columns.Add("ip", "IP");
            _grid.Columns.Add("cc", "国家");
            _grid.Columns.Add("colo", "机房");
            _grid.Columns.Add("conn", "连接 ms");
            _grid.Columns.Add("tls", "TLS ms");
            _grid.Columns.Add("ttfb", "TTFB ms");
            _grid.Columns.Add("speed", "速度 KB/s");
            _grid.Columns.Add("score", "分数");
            _grid.Columns["idx"].FillWeight = 6;
            _grid.Columns["ip"].FillWeight = 28;
            _grid.Columns["cc"].FillWeight = 8;
            _grid.Columns["colo"].FillWeight = 8;
            _grid.Columns["conn"].FillWeight = 13;
            _grid.Columns["tls"].FillWeight = 12;
            _grid.Columns["ttfb"].FillWeight = 13;
            _grid.Columns["speed"].FillWeight = 12;
            _grid.Columns["score"].FillWeight = 9;
            _grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(248, 249, 251);
            foreach (DataGridViewColumn col in _grid.Columns)
            {
                col.SortMode = DataGridViewColumnSortMode.NotSortable;
                col.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleLeft;
            }
            _grid.ColumnHeadersDefaultCellStyle.Padding = new Padding(6, 0, 6, 0);
            _grid.Columns["idx"].MinimumWidth = 76;
            _grid.Columns["idx"].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            _grid.Columns["idx"].HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
                        _grid.ScrollBars = ScrollBars.Vertical;
            _grid.CellDoubleClick += GridCellDoubleClick;
            _grid.CellPainting += GridCellPainting;

            var gridMenu = new ContextMenuStrip();
            var miHost = new ToolStripMenuItem("设为 host IP");
            var miProxy = new ToolStripMenuItem("设为 GitHub 代理");
            miHost.Click += delegate { SetRowAsHostIp(_gridMenuRow); };
            miProxy.Click += delegate { SetRowAsGitHubProxy(_gridMenuRow); };
            gridMenu.Items.Add(miHost);
            gridMenu.Items.Add(miProxy);
            gridMenu.Opening += delegate(object s, System.ComponentModel.CancelEventArgs e)
            {
                int r = _gridMenuRow;
                if (r < 0 || r >= _grid.Rows.Count)
                {
                    e.Cancel = true;
                    return;
                }
                var ip = _grid.Rows[r].Cells[1].Value as string;
                if (string.IsNullOrEmpty(ip))
                {
                    e.Cancel = true;
                    return;
                }
                miHost.Enabled = !_busy && !HostsManager.ReadManagedIps(_cfg).Contains(ip.Trim());
            };
            _grid.ContextMenuStrip = gridMenu;
            _grid.CellMouseDown += delegate(object s, DataGridViewCellMouseEventArgs e)
            {
                if (e.Button != MouseButtons.Right) return;
                if (e.RowIndex < 0 || e.RowIndex >= _grid.Rows.Count)
                {
                    _gridMenuRow = -1;
                    return;
                }
                _gridMenuRow = e.RowIndex;
                _grid.ClearSelection();
                _grid.Rows[e.RowIndex].Selected = true;
                try { _grid.CurrentCell = _grid.Rows[e.RowIndex].Cells[1]; }
                catch { }
            };
            _gridTip.SetToolTip(_grid, "双击任意一行：把该 IP 写入 hosts；右键：设为 hosts IP 或 GitHub 代理");

            Controls.Add(_grid);
            SlimScroll.Attach(_grid);
            Controls.Add(top);
            Controls.Add(bottom);
            MarkSelectedRows();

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
                try
                {
                    var wa = Screen.FromControl(this).WorkingArea;
                    int w = Math.Min(Width, 1240);
                    int h = Math.Min(Height, 940);
                    if (w > wa.Width - 20) w = Math.Max(880, wa.Width - 20);
                    if (h > wa.Height - 48) h = Math.Max(600, wa.Height - 48);
                    Size = new Size(w, h);
                    CenterToScreen();
                }
                catch { }
                FitGridColumns();
                LoadState();
                ScheduleNext();
                CheckPublishConfig();
                if (_cfg.Str("cfWizardDone", "") != "true" && _cfg.Str("probeHost", "").Trim().Length == 0)
                {
                    using (var wiz = new WizardForm(_cfg, _log))
                    {
                        if (wiz.ShowDialog(this) != DialogResult.OK)
                        {
                            // 关闭向导（稍后配置）视为不继续使用：直接退出，不打开主界面
                            _reallyExit = true;
                            Close();
                            return;
                        }
                        CheckPublishConfig();
                    }
                }
                if (_cfg.Bool("githubWebProxy", false)) StartProxy(false);
                if (_cfg.Bool("startMinimized", false))
                {
                    WindowState = FormWindowState.Minimized;
                    Hide();
                }
                if (_cfg.Bool("runOnStart", false)) BeginInvoke(new Action(delegate { RunCycle(); }));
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
            menu.Items.Add("检测", null, delegate { RunCycle(); });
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
                try { if (_lastResult != null) StateStore.Save(_lastResult); } catch { }
                try { GitHubWebProxy.Stop(_cfg, _log); } catch { }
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


        private void PumpProxyLog()
        {
            try
            {
                var q = GitHubWebProxy.DrainLog(60);
                if (q == null || q.Length == 0) return;
                foreach (var line in q) AppendLog("  [proxy] " + line);
            }
            catch { }
        }

        private static string SizeText(long bytes)
        {
            if (bytes < 1024) return bytes.ToString() + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.0") + " KB";
            if (bytes < 1024L * 1024 * 1024) return (bytes / 1024.0 / 1024.0).ToString("0.0") + " MB";
            return (bytes / 1024.0 / 1024.0 / 1024.0).ToString("0.00") + " GB";
        }

        private void UpdateProxyStat()
        {
            bool show = _chkProxy.Checked;
            if (_lblPxSpeed.Visible != show)
            {
                _lblPxSpeed.Visible = show;
                _lblPxConn.Visible = show;
                _lblPxTotal.Visible = show;
                _statLastAt = DateTime.Now;
                _statLastTotal = GitHubWebProxy.TotalBytes;
            }
            if (!show) return;
            var total = GitHubWebProxy.TotalBytes;
            var now = DateTime.Now;
            double secs = (now - _statLastAt).TotalSeconds;
            if (secs >= 1.0)
            {
                long delta = total - _statLastTotal;
                if (delta < 0) delta = 0;
                _lblPxSpeed.Text = "速度 " + SizeText((long)(delta / secs)) + "/s";
                _statLastTotal = total;
                _statLastAt = now;
            }
            _lblPxConn.Text = "连接 " + GitHubWebProxy.Active;
            _lblPxTotal.Text = "总计 " + SizeText(total);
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
            PumpProxyLog();
            UpdateProxyStat();
            if (GitHubWebProxy.SelectedIp() != _markedIp) MarkSelectedRows();
            if (GitHubWebProxy.IsRunning && _cfg.Bool("githubWebProxySystemProxy", true))
            {
                _sysProxyTick++;
                if (_sysProxyTick % 10 == 0)
                {
                    if (!_sysProxyYield)
                    {
                        if (!SystemProxy.Match(_cfg))
                        {
                            _sysProxyYield = true;
                            _log.Write("[webproxy] 系统代理已被其它程序接管（ProxyServer=\"" + SystemProxy.ProxyServer() + "\"），先让行，等它释放后再恢复");
                        }
                    }
                    else if (SystemProxy.Cleared())
                    {
                        if (SystemProxy.Apply(_cfg, _log))
                        {
                            _sysProxyYield = false;
                            _log.Write("[webproxy] 其它程序已释放系统代理，已恢复 127.0.0.1:" + _cfg.Int("githubProxyPort", 8080));
                        }
                    }
                }
            }
            if (!_busy && DateTime.Now >= _nextRun) RunCycle();
        }

        private void BtnProbeClick(object sender, EventArgs e) { RunCycle(); }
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

        private bool CanPublish()
        {
            return _cfg.Token.Length > 0
                   && _cfg.Str("repoOwner", "").Trim().Length > 0
                   && _cfg.Str("repoName", "").Trim().Length > 0;
        }

        private void CheckPublishConfig()
        {
            _log.Write(CanPublish()
                ? "[publish] 仓库配置完整，每次检测后自动发布"
                : "[config] 未配置 PAT 或发布仓库，只检测 IP，不同步数据");
        }

        private void OpenConfig()
        {
            using (var dlg = new SettingsForm(_cfg, _log))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                CheckPublishConfig();
                _log.Write("[config] 配置已保存: " + _cfg.Path);
                if (dlg.ProxyChanged && _chkProxy.Checked)
                {
                    StopProxy();
                    StartProxy(false);
                }
            }
        }

        private void OpenHostsForm()
        {
            using (var dlg = new HostsForm(_cfg, _log))
            {
                dlg.ShowDialog(this);
            }
        }

        private void BtnProxyClick(object sender, EventArgs e)
        {
            bool want = _chkProxy.Checked;
            _cfg.Set("githubWebProxy", want ? "true" : "false");
            try { _cfg.Save(); } catch { }
            if (want) StartProxy(true); else StopProxy();
        }

        private void StartProxy(bool userInitiated)
        {
            if (GitHubWebProxy.IsRunning)
            {
                _chkProxy.Checked = true;
                return;
            }
            Task.Factory.StartNew(delegate
            {
                bool ok = false;
                string err = null;
                try { ok = GitHubWebProxy.Start(_cfg, _log); }
                catch (Exception ex) { err = ex.Message; }
                if (IsDisposed) return;
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        _chkProxy.Checked = ok;
            _sysProxyYield = false;
                        UpdateProxyStat();
                        if (!ok)
                        {
                            _log.Write("[webproxy] 启动失败" + (err == null ? "" : ": " + err));
                            if (userInitiated)
                                MessageBox.Show(this, "GitHub 代理启动失败" + (err == null ? "" : "：" + err),
                                    "GitHub 代理", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }
                        else _log.Write("[webproxy] 代理已启动");
                    }));
                }
                catch { }
            });
        }

        private void StopProxy()
        {
            try { GitHubWebProxy.Stop(_cfg, _log); }
            catch (Exception ex) { _log.Write("[webproxy] 停止失败: " + ex.Message); }
            UpdateProxyStat();
        }

        private void RunCycle()
        {
            if (_busy) return;
            // 仓库配置完整就自动发布，不再需要单独的「检测并发布」入口
            bool publish = CanPublish();
            _busy = true;
            _speedGen++;
            // 手动或定时触发后，下一次定时都从本次开始时间重新计算
            ScheduleNext(DateTime.Now);
            _btnProbe.Enabled = false;
            _lblState.Text = "状态: 检测中…";
            _lblState.ForeColor = Color.FromArgb(230, 126, 34);

            var onEach = new Action<ProbeResult>(delegate(ProbeResult pr)
            {
                // 不在 UI 线程做重活，这里只记录；表格在结束后刷新
            });

            Task.Run(async () =>
            {
                var onProgress = new Action<int, int, int>(delegate(int d, int t, int rnd)
                {
                    try
                    {
                        if (IsDisposed) return;
                        BeginInvoke((Action)delegate
                        {
                            int pct = t > 0 ? (int)Math.Round(d * 100.0 / t) : 0;
                            _lblState.Text = "状态: 检测中… 第" + rnd + "轮 " + d + "/" + t + "（" + pct + "%）";
                            _lblState.ForeColor = Color.FromArgb(230, 126, 34);
                        });
                    }
                    catch { }
                });
                var result = await Pipeline.Run(_cfg, _log, publish, _cfg.Bool("hostsEnabled", true), onEach, _cfg.Bool("speedTestAsync", true), onProgress);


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
                        if (p.Length >= 6) rows.Add(p);
                        continue;
                    }
                    int eq = line.IndexOf('=');
                    if (eq > 0) kv[line.Substring(0, eq)] = line.Substring(eq + 1);
                }
                if (kv.Count == 0) return;

                _grid.Rows.Clear();
                int i = 1;
                foreach (var p in rows) _grid.Rows.Add(i++, p[0], p[1], p.Length > 7 ? p[7] : "", p[2], p[3], p[4], p.Length > 6 ? p[6] : "", p[5]);

                string bestIp, bestScore, bestColo, hostsIp, cand, r1, r2, pub, when, okStr, errStr;
                kv.TryGetValue("best", out bestIp);
                kv.TryGetValue("score", out bestScore);
                kv.TryGetValue("bestcolo", out bestColo);
                kv.TryGetValue("hosts", out hostsIp);
                SetIpLabel("上次最优: " + (!string.IsNullOrEmpty(bestIp) ? bestIp + "（分数 " + (bestScore ?? "") +
                              (string.IsNullOrEmpty(bestColo) ? "" : " · " + bestColo) + "）" : "-") +
                              "    hosts: " + (string.IsNullOrEmpty(hostsIp) ? "-" : hostsIp));
                kv.TryGetValue("candidates", out cand);
                kv.TryGetValue("r1", out r1);
                kv.TryGetValue("r2", out r2);
                kv.TryGetValue("publish", out pub);
                _lblInfo.Text = "上次: 候选 " + (cand ?? "0") + " / 一轮 " + (r1 ?? "0") + " / 二轮 " + (r2 ?? "0") + " / 发布 " + PubText(pub ?? "");

                kv.TryGetValue("time", out when);
                kv.TryGetValue("success", out okStr);
                kv.TryGetValue("error", out errStr);
                bool ok = string.Equals(okStr, "True", StringComparison.OrdinalIgnoreCase);
                _lblState.Text = "状态: 就绪（上次 " + (when ?? "") + (ok ? " 正常" : " 失败") + "）";
                _lblState.ForeColor = ok ? Color.FromArgb(20, 130, 60) : Color.Firebrick;
                _log.Write("=== 已载入上次运行记录（" + (when ?? "") + "）" + (ok ? "" : "：" + (errStr ?? "")) + " ===");
                MarkSelectedRows();
                ScrollGridTop();
            }
            catch (Exception ex) { _log.Write("[warn] 载入运行记录失败: " + ex.Message); }
        }

        private void ScrollGridTop()
        {
            try { if (_grid.Rows.Count > 0) _grid.FirstDisplayedScrollingRowIndex = 0; }
            catch { }
        }

        private void MarkSelectedRows()
        {
            try
            {
                var ips = HostsManager.ReadManagedIps(_cfg);
                var sel = GitHubWebProxy.SelectedIp();
                _markedIp = sel;
                if (_proxyWarnIp.Length > 0 && !string.Equals(sel, _proxyWarnIp, StringComparison.Ordinal))
                {
                    _proxyWarnIp = "";
                    _proxyIpWarn = "";
                    RenderIpLabel();
                }
                var green = Color.FromArgb(20, 130, 60);
                var blue = Color.FromArgb(24, 90, 180);
                if (_boldFont == null) _boldFont = new Font(_grid.Font, FontStyle.Bold);
                foreach (DataGridViewRow row in _grid.Rows)
                {
                    var ip = row.Cells[1].Value as string;
                    bool inHosts = ip != null && ip.Length > 0 && ips.Contains(ip);
                    bool isProxy = ip != null && ip.Length > 0 && ip == sel;
                    bool hit = inHosts || isProxy;
                    row.DefaultCellStyle.ForeColor = isProxy ? blue : (inHosts ? green : SystemColors.ControlText);
                    row.DefaultCellStyle.Font = hit ? _boldFont : null;
                    row.DefaultCellStyle.SelectionForeColor = hit ? Color.White : SystemColors.HighlightText;
                    row.Tag = isProxy ? "github" : (inHosts ? "host" : null);
                }
            }
            catch { }
        }

        private void GridCellPainting(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.ColumnIndex != 1 || e.RowIndex < 0 || e.RowIndex >= _grid.Rows.Count) return;
            var tag = _grid.Rows[e.RowIndex].Tag as string;
            var ip = e.Value as string;
            if (string.IsNullOrEmpty(tag) || string.IsNullOrEmpty(ip)) return;

            e.Paint(e.CellBounds, DataGridViewPaintParts.All);
            var g = e.Graphics;
            var badgeFont = new Font(e.CellStyle.Font.FontFamily, Math.Max(8f, e.CellStyle.Font.Size - 2f), FontStyle.Bold);
            try
            {
                int h = Math.Min(e.CellBounds.Height - 4, 20);
                int w = TextRenderer.MeasureText(g, tag, badgeFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Width + 14;
                int x = e.CellBounds.Left + 4 + TextRenderer.MeasureText(g, ip, e.CellStyle.Font).Width + 10;
                int y = e.CellBounds.Top + (e.CellBounds.Height - h) / 2;
                if (x + w > e.CellBounds.Right - 2) w = e.CellBounds.Right - 2 - x;
                if (w < 10) { e.Handled = true; return; }

                var color = tag == "github" ? Color.FromArgb(24, 90, 180) : Color.FromArgb(20, 130, 60);
                using (var brush = new SolidBrush(color)) g.FillRectangle(brush, x, y, w, h);
                TextRenderer.DrawText(g, tag, badgeFont, new Rectangle(x, y - 1, w, h), Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            }
            finally { badgeFont.Dispose(); }
            e.Handled = true;
        }

        private void GridCellDoubleClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= _grid.Rows.Count) return;
            var cell = _grid.Rows[e.RowIndex].Cells[1].Value as string;
            if (string.IsNullOrEmpty(cell)) return;
            SwitchHostsIp(cell.Trim());
        }

        private void SetRowAsHostIp(int rowIndex)
        {
            if (_busy || rowIndex < 0 || rowIndex >= _grid.Rows.Count) return;
            var ip = _grid.Rows[rowIndex].Cells[1].Value as string;
            if (string.IsNullOrEmpty(ip)) return;
            SwitchHostsIp(ip.Trim());
        }

        private void SetRowAsGitHubProxy(int rowIndex)
        {
            if (rowIndex < 0 || rowIndex >= _grid.Rows.Count) return;
            var ip = _grid.Rows[rowIndex].Cells[1].Value as string;
            if (string.IsNullOrEmpty(ip)) return;
            ip = ip.Trim();
            if (!GitHubWebProxy.SetUpstreamIp(ip, _cfg, _log)) return;
            MarkSelectedRows();
            _lblState.Text = GitHubWebProxy.IsRunning
                ? "状态: GitHub 代理已切换到 " + ip
                : "状态: GitHub 代理 IP 已设为 " + ip + "（启动代理后生效）";
            _lblState.ForeColor = Color.FromArgb(24, 90, 180);

            int gen = ++_proxyVerifyGen;
            _log.Write("[webproxy] 正在校验 " + ip + " 能否访问 GitHub …");
            Task.Factory.StartNew(delegate
            {
                string err;
                bool ok = GitHubWebProxy.VerifyIp(_cfg, _log, ip, out err);
                if (IsDisposed) return;
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (gen != _proxyVerifyGen) return;
                        if (ok)
                        {
                            _log.Write("[webproxy] " + ip + " GitHub 校验通过");
                            if (string.Equals(_proxyWarnIp, ip, StringComparison.Ordinal))
                            {
                                _proxyWarnIp = "";
                                _proxyIpWarn = "";
                                RenderIpLabel();
                            }
                            return;
                        }

                        if (!string.Equals(GitHubWebProxy.SelectedIp(), ip, StringComparison.Ordinal)) return;
                        if (string.IsNullOrEmpty(err)) err = "未知错误";
                        if (err.Length > 60) err = err.Substring(0, 60) + "…";
                        _log.Write("[webproxy] " + ip + " GitHub 校验失败: " + err);
                        GitHubWebProxy.RejectUpstreamIp(ip, _cfg, _log);
                        _proxyWarnIp = ip;
                        _proxyIpWarn = "GitHub 校验失败: " + err;
                        RenderIpLabel();
                        MarkSelectedRows();
                    });
                }
                catch { }
            });
        }

        private void SwitchHostsIp(string ip)
        {
            try
            {
                if (_busy || string.IsNullOrEmpty(ip)) return;
                ip = ip.Trim();
                if (ip.Length == 0) return;

                if (HostsManager.ReadManagedIps(_cfg).Contains(ip))
                {
                    _log.Write("[hosts] " + ip + " 已是 hosts IP");
                    SetHostsLabel(ip);
                    MarkSelectedRows();
                    _lblState.Text = "状态: 就绪（hosts 已是 " + ip + "）";
                    _lblState.ForeColor = Color.FromArgb(20, 130, 60);
                    return;
                }

                _busy = true;
                _btnProbe.Enabled = false;
                _lblState.Text = "状态: 正在切换 hosts → " + ip;
                _lblState.ForeColor = SystemColors.ControlText;
                _log.Write("[hosts] 切换到 " + ip + " …");

                Task.Factory.StartNew(delegate
                {
                    HostsManager.ApplyResult ar = null;
                    string err = null;
                    try { ar = HostsManager.Apply(_cfg, ip, _log, false); }
                    catch (Exception ex) { err = ex.Message; }

                    BeginInvoke((MethodInvoker)delegate
                    {
                        _busy = false;
                        _btnProbe.Enabled = true;

                        if (err != null || ar == null || !ar.Ok)
                        {
                            var msg = err != null ? err : (ar != null ? ar.Message : "未知错误");
                            _log.Write("[hosts] 切换失败: " + msg);
                            _lblState.Text = "状态: 切换 hosts 失败";
                            _lblState.ForeColor = Color.Firebrick;
                            MessageBox.Show(this, msg, "切换 hosts IP", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            return;
                        }

                        _log.Write("[hosts] 已切换 hosts IP -> " + ip + (ar.Changed ? "（已写入）" : "（无变化）"));
                        SetHostsLabel(ip);
                        MarkSelectedRows();
                        _lblState.Text = "状态: 就绪（hosts 已切换为 " + ip + "）";
                        _lblState.ForeColor = Color.FromArgb(20, 130, 60);
                    });
                });
            }
            catch (Exception ex) { _log.Write("[hosts] 切换异常: " + ex.Message); }
        }

        private void SetIpLabel(string text)
        {
            _ipLabelBase = text ?? "";
            RenderIpLabel();
        }

        private void RenderIpLabel()
        {
            if (_lblIp.IsDisposed) return;
            _lblIp.Text = _ipLabelBase + (_proxyIpWarn.Length > 0 ? "    " + _proxyIpWarn : "");
            _lblIp.ForeColor = _proxyIpWarn.Length > 0 ? Color.Firebrick : SystemColors.ControlText;
        }

        private void SetHostsLabel(string ip)
        {
            var t = _ipLabelBase;
            int k = t.IndexOf("hosts:", StringComparison.Ordinal);
            if (k < 0) _ipLabelBase = t + "    hosts: " + ip;
            else _ipLabelBase = t.Substring(0, k) + "hosts: " + ip;
            RenderIpLabel();
        }

        private static string PubText(string st)
        {
            switch (st)
            {
                case "pushed": return "已推送";
                case "unchanged": return "列表未变";
                case "skipped": return "未发布";
                case "wait-speed": return "等待测速";
                case "failed": return "失败";
                case "": return "-";
                default: return st;
            }
        }
        private void ApplyResult(RunResult r)
        {
            _lastResult = r;
            _busy = false;
            _btnProbe.Enabled = true;
            _grid.Rows.Clear();
            int i = 1;
            foreach (var pr in r.Top)
            {
                _grid.Rows.Add(i++, pr.Cand.Ip, pr.Cand.Country, pr.Colo,
                    pr.ConnectMs.ToString("0"), pr.TlsMs.ToString("0"), pr.TtfbMs.ToString("0"),
                    pr.SpeedKbps > 0 ? pr.SpeedKbps.ToString("0") : "",
                    pr.Score.ToString("0"));
            }
            _lblState.Text = r.Success ? "状态: 正常" : "状态: 失败 - " + r.Error;
            _lblState.ForeColor = r.Success ? Color.FromArgb(20, 130, 60) : Color.Firebrick;
            SetIpLabel("当前最优: " + (r.BestIp.Length > 0 ? r.BestIp + "（TLS " + r.BestScore.ToString("0") + " ms" +
                          (r.BestColo.Length > 0 ? " · " + r.BestColo : "") + "）" : "-") +
                          "    hosts: " + (r.HostsIp.Length > 0 ? r.HostsIp : "-"));
            _lblInfo.Text = "候选 " + r.Candidates + " / 一轮 " + r.Round1Pass + " / 二轮 " + r.Round2Pass +
                             " / 发布 " + PubText(r.PublishState);
            UpdateNextLabel();
            SaveState(r);
            MarkSelectedRows();
            ScrollGridTop();

            if (!Visible)
            {
                // 通知气泡已按用户要求关闭：结果只在主界面与日志里体现
            }

            StartSpeedTest(r);
        }

        private void StartSpeedTest(RunResult r)
        {
            if (r == null || r.Top == null || r.Top.Count == 0) return;
            if (!_cfg.Bool("speedTestEnabled", true)) return;

            int gen = ++_speedGen;
            var list = (r.Round1Top != null && r.Round1Top.Count > 0 ? r.Round1Top : r.Top).ToList();
            int total = list.Count;
            int done = 0;

            _log.Write("[speed] 后台测速 " + total + " 个（并发 " + _cfg.Int("speedConcurrency", 8) +
                       "，每个 " + (_cfg.Int("speedCapBytes", 262144) / 1024) + " KB）…");
            _lblState.Text = "状态: 测速中 0/" + total;
            _lblState.ForeColor = SystemColors.ControlText;

            var outcome = new SpeedOutcome();
            Task.Factory.StartNew(delegate
            {
                try
                {
                    Pipeline.SpeedAll(_cfg, list, _log, delegate(ProbeResult pr)
                    {
                        int n = Interlocked.Increment(ref done);
                        BeginInvoke((MethodInvoker)delegate
                        {
                            if (gen != _speedGen) return;
                            var ip = pr.Cand.Ip;
                            for (int k = 0; k < _grid.Rows.Count; k++)
                            {
                                if ((_grid.Rows[k].Cells[1].Value as string) == ip)
                                {
                                    _grid.Rows[k].Cells[7].Value = pr.SpeedKbps > 0 ? pr.SpeedKbps.ToString("0") : "";
                                    break;
                                }
                            }
                            for (int t = 0; t < r.Top.Count; t++)
                            {
                                if (r.Top[t].Cand.Ip == ip) { r.Top[t].SpeedKbps = pr.SpeedKbps; break; }
                            }
                            _lblState.Text = "状态: 测速中 " + n + "/" + total;
                            if (n % 10 == 0) { try { StateStore.Save(r); } catch { } }
                        });
                    }, outcome).GetAwaiter().GetResult();
                }
                catch (Exception ex) { _log.Write("[warn] 后台测速异常: " + ex.Message); }

                bool aborted = outcome.Aborted;
                List<ProbeResult> sortedAll, sortedTop;
                if (aborted)
                {
                    // 被限速：速度数据不可信，整体按延迟排序，避免把好 IP 挤下去
                    _log.Write("[speed] 因 429 限速中止（" + outcome.Limited + " 个 429），列表按延迟排序");
                    sortedAll = list.OrderBy(x => x.Score).ToList();
                    Pipeline.MergeSpeeds(r.Top, list);
                    sortedTop = r.Top.OrderBy(x => x.Score).ToList();
                }
                else
                {
                    var measuredAll = list.Where(x => x.SpeedKbps > 0).ToList();
                    var restAll = list.Where(x => x.SpeedKbps <= 0).ToList();
                    measuredAll.Sort((a, b) => b.SpeedKbps.CompareTo(a.SpeedKbps));
                    restAll.Sort((a, b) => a.Score.CompareTo(b.Score));
                    sortedAll = measuredAll.Concat(restAll).ToList();

                    Pipeline.MergeSpeeds(r.Top, list);
                    var m2 = r.Top.Where(x => x.SpeedKbps > 0).ToList();
                    var r2 = r.Top.Where(x => x.SpeedKbps <= 0).ToList();
                    m2.Sort((a, b) => b.SpeedKbps.CompareTo(a.SpeedKbps));
                    r2.Sort((a, b) => a.Score.CompareTo(b.Score));
                    sortedTop = m2.Concat(r2).ToList();
                }
                int measuredCount = aborted ? 0 : list.Count(x => x.SpeedKbps > 0);

                if (r.WantPublish && CanPublish())
                {
                    try
                    {
                        var st = Pipeline.PublishBoth(_cfg, sortedAll, sortedTop, r, _log).GetAwaiter().GetResult();
                        r.PublishState = st;
                        _log.Write("[publish] " + st);
                    }
                    catch (Exception pex) { r.PublishState = "failed"; _log.Write("[warn] 发布失败: " + pex.Message); }
                }
                else if (r.WantPublish)
                {
                    r.PublishState = "skipped";
                    _log.Write("[publish] 未配置 PAT 或仓库，跳过提交");
                }

                BeginInvoke((MethodInvoker)delegate
                {
                    if (gen != _speedGen) return;
                    r.Top = sortedTop;
                    try
                    {
                        _busy = true;
                        _grid.Rows.Clear();
                        int idx = 1;
                        foreach (var pr in sortedTop)
                        {
                            _grid.Rows.Add(idx++, pr.Cand.Ip, pr.Cand.Country, pr.Colo,
                                pr.ConnectMs.ToString("0"), pr.TlsMs.ToString("0"), pr.TtfbMs.ToString("0"),
                                pr.SpeedKbps > 0 ? pr.SpeedKbps.ToString("0") : "",
                                pr.Score.ToString("0"));
                        }
                        MarkSelectedRows();
                        ScrollGridTop();
                    }
                    catch { }
                    finally { _busy = false; }

                    _lblState.Text = aborted
                        ? "状态: 检测完成（测速因限速中止，按延迟排序）"
                        : "状态: 检测完成（测速 " + measuredCount + "/" + total + "，已按速度排序）";
                    _lblState.ForeColor = Color.FromArgb(20, 130, 60);
                    try { StateStore.Save(r); } catch { }
                    _log.Write("[speed] 后台测速完成 " + measuredCount + "/" + total +
                               (aborted ? "（限速中止）" : "") +
                               (measuredCount > 0 ? "，最快 " + Pipeline.SpeedText(list.Where(x => x.SpeedKbps > 0).Max(x => x.SpeedKbps)) + "/s" : ""));
                });
            });
        }
    }

    internal static class Program
    {
        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int processId);
        [DllImport("kernel32.dll")]
        private static extern bool AllocConsole();

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

        [DllImport("user32.dll")]
        private static extern int GetWindowTextLength(IntPtr hWnd);

        /// <summary>枚举进程的顶层窗口（含收进托盘后隐藏的窗口）。</summary>
        private static IntPtr FindTopWindow(uint pid)
        {
            IntPtr best = IntPtr.Zero;
            EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                uint p;
                GetWindowThreadProcessId(h, out p);
                if (p == pid && GetWindowTextLength(h) > 0) { best = h; return false; }
                return true;
            }, IntPtr.Zero);
            return best;
        }

        /// <summary>把已在运行的实例叫到前台；找不到窗口就静默退出，不弹提示。</summary>
        private static void ActivateExisting()
        {
            var me = Process.GetCurrentProcess();
            foreach (var other in Process.GetProcessesByName(me.ProcessName))
            {
                if (other.Id == me.Id) continue;
                var h = IntPtr.Zero;
                for (int i = 0; i < 10 && h == IntPtr.Zero; i++)
                {
                    h = other.MainWindowHandle;
                    if (h == IntPtr.Zero) h = FindTopWindow((uint)other.Id);
                    if (h == IntPtr.Zero) Thread.Sleep(100);
                }
                if (h == IntPtr.Zero) continue;
                ShowWindow(h, 9); // SW_RESTORE
                ShowWindow(h, 5); // SW_SHOW（收进托盘时也能显示）
                SetForegroundWindow(h);
                return;
            }
        }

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

            // 探测是阻塞式 TLS 握手，并发 = 线程数；不抬高线程池下限会被限流成“假超时”
            int conc = Math.Max(32, cfg.Int("concurrency", 16));
            int minThreads, minIo;
            ThreadPool.GetMinThreads(out minThreads, out minIo);
            ThreadPool.SetMinThreads(Math.Max(minThreads, conc + 32), Math.Max(minIo, conc + 32));
            ServicePointManager.DefaultConnectionLimit = Math.Max(ServicePointManager.DefaultConnectionLimit, conc + 16);

            if (args.Any(a => string.Equals(a, "--proxy-guard", StringComparison.OrdinalIgnoreCase)))
            {
                int gpid = 0, gport = cfg.Int("githubProxyPort", 8080);
                for (int i = 0; i < args.Length - 1; i++)
                {
                    if (string.Equals(args[i], "--proxy-guard", StringComparison.OrdinalIgnoreCase)) int.TryParse(args[i + 1], out gpid);
                    else if (string.Equals(args[i], "--port", StringComparison.OrdinalIgnoreCase)) int.TryParse(args[i + 1], out gport);
                }
                return ProxyGuard.Run(gpid, gport, log);
            }

            if (args.Any(a => string.Equals(a, "--deploy", StringComparison.OrdinalIgnoreCase)))
            {
                AttachConsole(-1);
                Func<string, string> arg = delegate(string name)
                {
                    for (int i = 0; i < args.Length - 1; i++)
                        if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
                    return "";
                };
                var worker = arg("-worker");
                if (worker.Length == 0) worker = CfDeploy.WorkerName();
                var deployLog = Path.Combine(dir, "deploy.log");
                try { File.Delete(deployLog); } catch { }
                Action<string> emit = delegate(string s)
                {
                    try { Console.WriteLine(s); } catch { }
                    try { File.AppendAllText(deployLog, s + "\r\n", Encoding.UTF8); } catch { }
                };
                emit("[deploy] account=" + arg("-account") + " domain=" + arg("-domain") + " worker=" + worker);
                var dr = CfDeploy.Run(cfg, log, arg("-account"), arg("-token"), arg("-domain"), worker, emit);
                emit("[deploy] ok=" + dr.Ok + (dr.Ok ? " upstream=" + dr.Upstream : " error=" + dr.Error));
                return dr.Ok ? 0 : 2;
            }

            if (args.Any(a => string.Equals(a, "--wizard", StringComparison.OrdinalIgnoreCase)))
            {
                using (var wiz = new WizardForm(cfg, log))
                {
                    if (wiz.ShowDialog() == DialogResult.OK)
                    {
                        // 部署完成后直接进入主界面，不要退出
                        ProxyGuard.Start(cfg, log);
                        Application.Run(new MainForm(cfg, log));
                    }
                }
                return 0;
            }

            if (once || dry)
            {
                AttachConsole(-1);
                var exit = 1;
                try
                {
                    bool canPublish = cfg.Token.Length > 0
                                      && cfg.Str("repoOwner", "").Trim().Length > 0
                                      && cfg.Str("repoName", "").Trim().Length > 0;
                    bool doPublish = !dry && canPublish;
                    if (!dry && !canPublish) Console.WriteLine("[config] 未配置 PAT 或发布仓库，只检测 IP，不同步数据");
                    var r = Pipeline.Run(cfg, log, doPublish, !dry && !noHosts, null, false).GetAwaiter().GetResult();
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
                    // 已有实例：直接把它叫到前台（收进托盘的也显示出来），不再提示“已在运行”
                    ActivateExisting();
                    return 0;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                ProxyGuard.Start(cfg, log);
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

namespace CfipClient
{
    // 界面化配置：常用项直接在窗口里改，代理设置单独弹窗
    // 按当前字体自适应宽度的按钮：不同 DPI / 缩放下文字不会被截断
    // Hosts 查看/编辑：上半是 Cloudflare 托管块（只读），下半是用户自定义块（可编辑、保存前校验）
    internal class HostsForm : Form
    {
        private readonly Config _cfg;
        private readonly Logger _log;
        private readonly TextBox _txtSys = new TextBox();
        private readonly TextBox _txtCustom = new TextBox();

        public HostsForm(Config cfg, Logger log)
        {
            _cfg = cfg;
            _log = log;
            Text = "Hosts";
            ClientSize = new Size(780, 660);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96F, 96F);
            Font = new Font("Microsoft YaHei UI", 9f);
            Icon = AppIcon.Load();

            var lblSys = new Label { Text = "系统生成（只读）", AutoSize = true, Location = new Point(16, 12) };
            _txtSys.Multiline = true;
            _txtSys.ReadOnly = true;
                        _txtSys.ScrollBars = ScrollBars.Vertical;
            _txtSys.Font = new Font("Consolas", 9f);
            _txtSys.BackColor = SystemColors.Window;
            _txtSys.Location = new Point(16, 36);
            _txtSys.Size = new Size(748, 210);

            var lblCustom = new Label { Text = "自定义 hosts（一行一个：IP 域名，保存时自动整理格式）", AutoSize = true, Location = new Point(16, 256) };
            _txtCustom.Multiline = true;
                        _txtCustom.ScrollBars = ScrollBars.Vertical;
            _txtCustom.AcceptsReturn = true;
            _txtCustom.WordWrap = false;
            _txtCustom.Font = new Font("Consolas", 9f);
            _txtCustom.Location = new Point(16, 280);
            _txtCustom.Size = new Size(748, 300);

            var foot = new FlowLayoutPanel
            {
                Location = new Point(16, 596),
                Size = new Size(748, 44),
                WrapContents = false,
                FlowDirection = FlowDirection.LeftToRight
            };
            var btnOpen = Ui.Button("打开 hosts 文件", 120);
            btnOpen.Click += delegate { try { Process.Start("notepad.exe", HostsManager.HostsPath); } catch (Exception ex) { MessageBox.Show(this, ex.Message, "打开失败"); } };
            foot.Controls.Add(btnOpen);
            Controls.Add(lblSys);
            Controls.Add(_txtSys);
            SlimScroll.Attach(_txtSys);
            Controls.Add(lblCustom);
            Controls.Add(_txtCustom);
            SlimScroll.Attach(_txtCustom);

            var right = new FlowLayoutPanel
            {
                Size = new Size(210, 44),
                Location = new Point(554, 596),
                WrapContents = false,
                FlowDirection = FlowDirection.RightToLeft
            };
            var btnCancel = Ui.Button("取消", 84);
            btnCancel.DialogResult = DialogResult.Cancel;
            var btnSave = Ui.Button("保存", 84);
            btnSave.Click += BtnSaveClick;
            right.Controls.Add(btnCancel);
            right.Controls.Add(btnSave);
            Controls.Add(right);
            Controls.Add(foot);
            AcceptButton = btnSave;
            CancelButton = btnCancel;

            Load += delegate { Reload(); _txtCustom.Focus(); };
        }

        private void Reload()
        {
            var sys = HostsManager.ReadManagedLines();
            _txtSys.Text = string.Join("\r\n", sys.ToArray());
            _txtSys.SelectionStart = 0;
            _txtSys.SelectionLength = 0;
            _txtCustom.Text = HostsManager.ReadCustomText().Replace("\r\n", "\n").Replace("\n", "\r\n");
            _txtCustom.SelectionStart = _txtCustom.TextLength;
        }

        private static bool IsIp(string s)
        {
            System.Net.IPAddress addr;
            return System.Net.IPAddress.TryParse(s, out addr);
        }

        private static readonly Regex HostRe = new Regex(@"^(?=.{1,253}$)([A-Za-z0-9](?:[A-Za-z0-9\-]{0,61}[A-Za-z0-9])?\.)*[A-Za-z0-9](?:[A-Za-z0-9\-]{0,61}[A-Za-z0-9])?$");

        /// <summary>整理 + 校验；返回 null 表示有错误（error 里带行号）。</summary>
        private List<string> BuildCustomLines(out string error)
        {
            error = null;
            var outp = new List<string>();
            var raw = _txtCustom.Text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (int i = 0; i < raw.Length; i++)
            {
                var line = raw[i].Trim();
                if (line.Length == 0) continue;
                if (line.StartsWith("#") || line.StartsWith(";"))
                {
                    outp.Add(line);
                    continue;
                }
                var parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2)
                {
                    error = "第 " + (i + 1) + " 行格式不对，应为：IP 域名";
                    return null;
                }
                if (!IsIp(parts[0]))
                {
                    error = "第 " + (i + 1) + " 行 IP 不合法：" + parts[0];
                    return null;
                }
                for (int k = 1; k < parts.Length; k++)
                {
                    if (!HostRe.IsMatch(parts[k]))
                    {
                        error = "第 " + (i + 1) + " 行域名不合法：" + parts[k];
                        return null;
                    }
                }
                outp.Add(parts[0] + " " + string.Join(" ", parts, 1, parts.Length - 1));
            }
            return outp;
        }

        private void BtnSaveClick(object sender, EventArgs e)
        {
            string err;
            var lines = BuildCustomLines(out err);
            if (lines == null)
            {
                MessageBox.Show(this, err, "格式错误", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var res = HostsManager.ApplyCustom(_cfg, lines, _log);
            if (!res.Ok)
            {
                MessageBox.Show(this, res.Message, "保存失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            _txtCustom.Text = string.Join("\r\n", lines.ToArray());
            _log.Write("[hosts] 自定义 hosts 已保存：" + lines.Count + " 行（" + res.Message + "）");
            DialogResult = DialogResult.OK;
            Close();
        }
    }

    internal static class Ui
    {
        public static void Fit(Button b, int minWidth)
        {
            b.AutoSize = true;
            b.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            b.Padding = new Padding(16, 6, 16, 6);
            b.MinimumSize = new Size(minWidth, 34);
            b.Margin = new Padding(0, 0, 10, 0);
        }

        public static Button Button(string text, int minWidth)
        {
            var b = new Button();
            b.Text = text;
            Fit(b, minWidth);
            return b;
        }
    }

    /// <summary>把控件内部的系统滚动条换成 Win10/11 的暗色细样式。</summary>
    internal static class SlimScroll
    {
        public const int BarWidth = 10;
        private const int SB_VERT = 1;
        private const int SIF_ALL = 0x17;
        private const uint WM_MOUSEWHEEL = 0x020A;
        private const uint EM_GETFIRSTVISIBLELINE = 0xCE;
        private const uint EM_LINESCROLL = 0xB6;

        [StructLayout(LayoutKind.Sequential)]
        private struct SCROLLINFO
        {
            public uint cbSize;
            public uint fMask;
            public int nMin;
            public int nMax;
            public uint nPage;
            public int nPos;
            public int nTrackPos;
        }

        [DllImport("user32.dll")]
        private static extern bool GetScrollInfo(IntPtr hWnd, int bar, ref SCROLLINFO si);

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        private static SCROLLINFO Info(Control c)
        {
            var si = new SCROLLINFO();
            si.cbSize = (uint)Marshal.SizeOf(typeof(SCROLLINFO));
            si.fMask = SIF_ALL;
            try { GetScrollInfo(c.Handle, SB_VERT, ref si); } catch { }
            return si;
        }

        private static void Metrics(Control c, out int pos, out int page, out int total)
        {
            var grid = c as DataGridView;
            if (grid != null)
            {
                total = Math.Max(1, grid.RowCount);
                page = Math.Max(1, grid.DisplayedRowCount(false));
                pos = Math.Max(0, grid.FirstDisplayedScrollingRowIndex);
                if (pos < 0) pos = 0;
                return;
            }
            var si = Info(c);
            total = si.nMax - si.nMin + 1;
            page = (int)si.nPage;
            pos = si.nPos - si.nMin;
        }

        private static void SetRatio(Control c, double ratio)
        {
            int pos, page, total;
            Metrics(c, out pos, out page, out total);
            if (page <= 0 || total <= page) return;
            int maxPos = Math.Max(1, total - page);
            int target = (int)Math.Round(Math.Max(0.0, Math.Min(1.0, ratio)) * maxPos);

            var grid = c as DataGridView;
            if (grid != null)
            {
                try { grid.FirstDisplayedScrollingRowIndex = target; } catch { }
                return;
            }

            int first = (int)SendMessage(c.Handle, EM_GETFIRSTVISIBLELINE, IntPtr.Zero, IntPtr.Zero);
            int delta = target - first;
            if (delta != 0) SendMessage(c.Handle, EM_LINESCROLL, IntPtr.Zero, (IntPtr)delta);
        }

        public static void Attach(Control inner)
        {
            try
            {
                if (inner == null || inner.Parent == null) return;
                var parent = inner.Parent;
                var host = new Panel();
                host.SuspendLayout();
                host.Dock = inner.Dock;
                host.Anchor = inner.Anchor;
                host.Margin = inner.Margin;
                host.BackColor = inner.BackColor;
                host.Size = inner.Size;

                int idx = parent.Controls.GetChildIndex(inner);
                var tlp = parent as TableLayoutPanel;
                int cellCol = 0, cellRow = 0;
                if (tlp != null)
                {
                    cellCol = tlp.GetColumn(inner);
                    cellRow = tlp.GetRow(inner);
                    host.MinimumSize = new Size(80, Math.Max(40, inner.Height));
                }
                parent.Controls.Remove(inner);
                if (tlp == null) host.Location = inner.Location;
                parent.Controls.Add(host);
                if (tlp != null) tlp.SetCellPosition(host, new TableLayoutPanelCellPosition(cellCol, cellRow));
                else if (idx >= 0) parent.Controls.SetChildIndex(host, idx);

                inner.Dock = DockStyle.None;
                inner.Anchor = AnchorStyles.Top | AnchorStyles.Left;
                inner.Margin = new Padding(0);
                host.Controls.Add(inner);

                var bar = new Bar(inner);
                host.Controls.Add(bar);
                bar.BringToFront();

                int sbwBase = SystemInformation.VerticalScrollBarWidth;
                Action refresh = delegate
                {
                    try
                    {
                        int mp, mpg, mt;
                        Metrics(inner, out mp, out mpg, out mt);
                        bool need = mpg > 0 && mt > mpg;
                        if (bar.Visible != need) bar.Visible = need;
                        if (need) bar.Invalidate();
                    }
                    catch { }
                };
                EventHandler relayout = delegate
                {
                    int hideW = Math.Max(sbwBase, (int)Math.Round(17.0 * host.DeviceDpi / 96.0)) + 6;
                    inner.SetBounds(0, 0, host.ClientSize.Width + hideW, host.ClientSize.Height);
                    int bw = Math.Max(BarWidth, (int)Math.Round(BarWidth * host.DeviceDpi / 96.0));
                    int pad = Math.Max(2, (int)Math.Round(3 * host.DeviceDpi / 96.0));
                    bar.SetBounds(Math.Max(0, host.ClientSize.Width - bw), pad, bw,
                                  Math.Max(24, host.ClientSize.Height - pad * 2));
                    refresh();
                };
                host.Resize += delegate { relayout(null, EventArgs.Empty); };
                inner.TextChanged += delegate { refresh(); };
                inner.Resize += delegate { refresh(); };
                inner.MouseWheel += delegate { refresh(); };
                var g = inner as DataGridView;
                if (g != null) g.Scroll += delegate { refresh(); };

                var sync = new System.Windows.Forms.Timer();
                sync.Interval = 300;
                sync.Tick += delegate { if (host.IsHandleCreated) refresh(); };
                sync.Start();
                host.Disposed += delegate { sync.Stop(); sync.Dispose(); };

                relayout(null, EventArgs.Empty);
                host.ResumeLayout();
            }
            catch { }
        }

        internal class Bar : Control
        {
            private readonly Control _inner;
            private bool _drag;
            private int _dragOffset;
            private bool _hot;

            public Bar(Control inner)
            {
                _inner = inner;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
                BackColor = Color.FromArgb(250, 250, 251);
                Cursor = Cursors.Default;
            }

            private int ThumbHeight(int page, int total)
            {
                int h = ClientSize.Height;
                if (total <= 0) return h;
                int thumb = (int)Math.Round(h * (double)page / total);
                if (thumb < 28) thumb = 28;
                if (thumb > h) thumb = h;
                return thumb;
            }

            private int ThumbTop(int pos, int page, int total, int thumb)
            {
                int h = ClientSize.Height;
                int maxPos = Math.Max(1, total - page);
                int y = (int)Math.Round((h - thumb) * (double)pos / maxPos);
                if (y < 0) y = 0;
                if (y + thumb > h) y = h - thumb;
                return y;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.Clear(BackColor);
                int pos, page, total;
                Metrics(_inner, out pos, out page, out total);
                if (page <= 0 || total <= page) return;

                int thumb = ThumbHeight(page, total);
                int y = ThumbTop(pos, page, total, thumb);
                var fill = (_hot || _drag) ? Color.FromArgb(139, 145, 153) : Color.FromArgb(188, 194, 202);
                int w = Math.Max(4, Width - 4);
                using (var b = new SolidBrush(fill))
                {
                    e.Graphics.FillRectangle(b, new Rectangle(2, y, w, thumb));
                }
            }

            private static GraphicsPath Round(Rectangle r, int d)
            {
                var p = new GraphicsPath();
                int dd = d * 2;
                if (r.Width < dd) dd = Math.Max(0, r.Width);
                if (r.Height < dd) dd = Math.Max(0, r.Height);
                if (dd <= 0) { p.AddRectangle(r); return p; }
                p.AddArc(r.X, r.Y, dd, dd, 180, 90);
                p.AddArc(r.Right - dd, r.Y, dd, dd, 270, 90);
                p.AddArc(r.Right - dd, r.Bottom - dd, dd, dd, 0, 90);
                p.AddArc(r.X, r.Bottom - dd, dd, dd, 90, 90);
                p.CloseFigure();
                return p;
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                int pos, page, total;
                Metrics(_inner, out pos, out page, out total);
                if (page <= 0 || total <= page) return;
                int thumb = ThumbHeight(page, total);
                int y = ThumbTop(pos, page, total, thumb);
                _drag = true;
                if (e.Y >= y && e.Y <= y + thumb)
                {
                    _dragOffset = e.Y - y;
                }
                else
                {
                    _dragOffset = thumb / 2;
                    SetRatio(_inner, (e.Y - _dragOffset) / (double)Math.Max(1, ClientSize.Height - thumb));
                }
                Invalidate();
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                if (!_hot) { _hot = true; Invalidate(); }
                if (!_drag) { Cursor = Cursors.Hand; return; }
                int pos, page, total;
                Metrics(_inner, out pos, out page, out total);
                int thumb = ThumbHeight(page, total);
                SetRatio(_inner, (e.Y - _dragOffset) / (double)Math.Max(1, ClientSize.Height - thumb));
                Invalidate();
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                _drag = false;
                Invalidate();
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                _hot = false;
                if (!_drag) Invalidate();
            }

            protected override void OnMouseWheel(MouseEventArgs e)
            {
                try { SendMessage(_inner.Handle, WM_MOUSEWHEEL, (IntPtr)(e.Delta << 16), IntPtr.Zero); } catch { }
                Invalidate();
            }
        }
    }

    /// <summary>Cloudflare Worker 一键部署：校验 Token → 查/建 zone → 上传 worker → 绑自定义域 → 验证 → 回填配置。</summary>
    internal static class CfDeploy
    {
        private const string Api = "https://api.cloudflare.com/client/v4";

        internal class Result
        {
            public bool Ok;
            public string Error = "";
            public string AccountId = "";
            public string ZoneId = "";
            public string Zone = "";
            public string Host = "";
            public string Upstream = "";
            public List<string> Steps = new List<string>();
        }

        public static string WorkerName()
        {
            return "gh";
        }

        public static byte[] WorkerJs()
        {
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                using (var st = asm.GetManifestResourceStream("worker.js"))
                {
                    if (st != null)
                    {
                        var buf = new byte[st.Length];
                        int read = 0;
                        while (read < buf.Length)
                        {
                            int n = st.Read(buf, read, buf.Length - read);
                            if (n <= 0) break;
                            read += n;
                        }
                        if (read > 0) return buf;
                    }
                }
            }
            catch { }
            var p = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "worker.js");
            return File.Exists(p) ? File.ReadAllBytes(p) : null;
        }

        private static HttpClient Client(string token)
        {
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }
            var handler = new HttpClientHandler();
            handler.UseProxy = false;
            handler.AllowAutoRedirect = true;
            var c = new HttpClient(handler);
            c.Timeout = TimeSpan.FromSeconds(120);
            c.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            c.DefaultRequestHeaders.UserAgent.ParseAdd("cfip-client/1.0");
            c.DefaultRequestHeaders.Accept.ParseAdd("application/json");
            return c;
        }

        private static string Send(HttpClient c, HttpMethod method, string url, HttpContent body)
        {
            var req = new HttpRequestMessage(method, url);
            if (body != null) req.Content = body;
            using (var res = c.SendAsync(req).Result)
            {
                return res.Content.ReadAsStringAsync().Result;
            }
        }

        private static bool IsOk(string json)
        {
            return Regex.IsMatch(json ?? "", "\"success\"\\s*:\\s*true");
        }

        private static string ErrOf(string json)
        {
            var m = Regex.Match(json ?? "", "\"message\"\\s*:\\s*\"(?<m>[^\"]*)\"");
            var cd = Regex.Match(json ?? "", "\"code\"\\s*:\\s*(?<c>\\d+)");
            var s = m.Success ? m.Groups["m"].Value : (json ?? "").Trim();
            if (s.Length > 300) s = s.Substring(0, 300);
            if (cd.Success) s = cd.Groups["c"].Value + " " + s;
            return s;
        }

        private static string First(string json, string pattern)
        {
            var m = Regex.Match(json ?? "", pattern);
            return m.Success ? m.Groups["v"].Value : null;
        }

        private static void Step(Result r, Logger log, Action<string> onStep, string text)
        {
            r.Steps.Add(text);
            if (log != null) log.Write("[deploy] " + text);
            if (onStep != null) onStep(text);
        }

        /// <summary>部署并回填配置。onStep 用于向导逐行回显（在后台线程调用）。</summary>
        public static Result Run(Config cfg, Logger log, string accountId, string token, string zone, string worker, Action<string> onStep)
        {
            var r = new Result();
            r.AccountId = (accountId ?? "").Trim();
            r.Zone = (zone ?? "").Trim().Trim('.');
            if (worker == null || worker.Trim().Length == 0) worker = WorkerName();
            r.Host = "gh." + r.Zone;
            r.Upstream = "https://" + r.Host;

            if (r.Zone.Length == 0) { r.Error = "请填写你的域名，例如 example.com"; return r; }
            if (token == null || token.Trim().Length == 0) { r.Error = "请填写 Cloudflare API Token"; return r; }

            var js = WorkerJs();
            if (js == null || js.Length == 0) { r.Error = "找不到 worker.js（应内嵌在程序里，或与 exe 放在同一目录）"; return r; }

            var autoHosts = new List<string>();
            try
            {
                using (var c = Client(token.Trim()))
                {
                    // 1. 校验 Token（OAuth token 不支持 verify，此时退回用 /accounts 校验）
                    var json = Send(c, HttpMethod.Get, Api + "/user/tokens/verify", null);
                    if (IsOk(json))
                    {
                        Step(r, log, onStep, "Token 有效");
                    }
                    else
                    {
                        var probe = Send(c, HttpMethod.Get, Api + "/accounts?per_page=1", null);
                        if (!IsOk(probe))
                        {
                            r.Error = "Token 无效或权限不足（" + ErrOf(json) + "）。请在 Cloudflare 控制台 My Profile → API Tokens 新建 API Token，权限：Account → Workers Scripts:Edit、Account Settings:Read；Zone → Zone:Read、DNS:Edit、Workers Routes:Edit。wrangler 的 OAuth 凭据不具备这些读权限。";
                            return r;
                        }
                        Step(r, log, onStep, "Token 有效（OAuth 凭据，已用 accounts 校验）");
                        json = probe;
                    }

                    // 2. 账号
                    if (r.AccountId.Length == 0)
                    {
                        json = Send(c, HttpMethod.Get, Api + "/accounts?per_page=1", null);
                        r.AccountId = First(json, "\"id\"\\s*:\\s*\"(?<v>[a-f0-9]{32})\"");
                        if (r.AccountId == null) { r.Error = "无法读取账号（Token 需含 Account Settings:Read）"; return r; }
                    }
                    Step(r, log, onStep, "账号 " + r.AccountId);

                    // 3. zone
                    json = Send(c, HttpMethod.Get, Api + "/zones?name=" + Uri.EscapeDataString(r.Zone), null);
                    r.ZoneId = First(json, "\"id\"\\s*:\\s*\"(?<v>[a-f0-9]{32})\"");
                    if (r.ZoneId == null)
                    {
                        var body = "{\"name\":\"" + r.Zone + "\",\"account\":{\"id\":\"" + r.AccountId + "\"},\"jump_start\":true,\"type\":\"full\"}";
                        json = Send(c, HttpMethod.Post, Api + "/zones", new StringContent(body, Encoding.UTF8, "application/json"));
                        r.ZoneId = First(json, "\"id\"\\s*:\\s*\"(?<v>[a-f0-9]{32})\"");
                        if (r.ZoneId == null) { r.Error = "域名 " + r.Zone + " 不在该账号下，且创建失败：" + ErrOf(json); return r; }
                        Step(r, log, onStep, "已创建 zone " + r.Zone);
                    }
                    else Step(r, log, onStep, "zone " + r.Zone + " 已存在");

                    // 4. 等 zone 生效（NS 未改会一直 pending）
                    var active = false;
                    for (int i = 0; i < 60; i++)
                    {
                        json = Send(c, HttpMethod.Get, Api + "/zones/" + r.ZoneId, null);
                        var status = First(json, "\"status\"\\s*:\\s*\"(?<v>[a-zA-Z]+)\"");
                        if (status == "active") { active = true; break; }
                        if (i == 0) Step(r, log, onStep, "等待 zone 生效（当前 " + status + "）");
                        Thread.Sleep(5000);
                    }
                    if (!active)
                    {
                        r.Error = "zone 未生效（status != active）。请先到域名注册商把 NS 改成 Cloudflare 分配的两条 NS，再重试部署。";
                        return r;
                    }
                    Step(r, log, onStep, "zone 已生效");

                    // 5. 上传 worker
                    using (var form = new MultipartFormDataContent())
                    {
                        var meta = new ByteArrayContent(Encoding.UTF8.GetBytes(
                            "{\"body_part\":\"worker.js\",\"compatibility_date\":\"2025-09-26\"}"));
                        meta.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
                        form.Add(meta, "metadata", "metadata.json");

                        var wc = new ByteArrayContent(js);
                        wc.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/javascript");
                        form.Add(wc, "worker.js", "worker.js");

                        json = Send(c, HttpMethod.Put, Api + "/accounts/" + r.AccountId + "/workers/scripts/" + worker, form);
                    }
                    if (!IsOk(json)) { r.Error = "上传 worker 失败：" + ErrOf(json); return r; }
                    Step(r, log, onStep, "worker 「" + worker + "」已上传（" + (js.Length / 1024) + " KB）");

                    // 6. 绑自定义域
                    var domainBody = "{\"environment\":\"production\",\"hostname\":\"" + r.Host +
                                     "\",\"service\":\"" + worker + "\",\"zone_id\":\"" + r.ZoneId + "\"}";
                    json = Send(c, HttpMethod.Put, Api + "/accounts/" + r.AccountId + "/workers/domains",
                                new StringContent(domainBody, Encoding.UTF8, "application/json"));
                    if (!IsOk(json))
                    {
                        var err = ErrOf(json);
                        if (err.IndexOf("already", StringComparison.OrdinalIgnoreCase) < 0 &&
                            err.IndexOf("exist", StringComparison.OrdinalIgnoreCase) < 0)
                        { r.Error = "绑定自定义域 " + r.Host + " 失败：" + err; return r; }
                        Step(r, log, onStep, "自定义域已存在，跳过");
                    }
                    else Step(r, log, onStep, "已绑定 " + r.Host + " → " + worker);

                    // 6.5 收集该 zone 下所有指向 Worker 的自定义域（作为加速域名）
                    autoHosts = new List<string>();
                    try
                    {
                        for (int page = 1; page <= 20; page++)
                        {
                            var domJson = Send(c, HttpMethod.Get,
                                Api + "/accounts/" + r.AccountId + "/workers/domains?per_page=100&page=" + page, null);
                            if (!IsOk(domJson)) break;
                            int got = 0;
                            foreach (Match m in Regex.Matches(domJson, "\"hostname\"\\s*:\\s*\"(?<v>[^\"]+)\""))
                            {
                                got++;
                                var h = m.Groups["v"].Value.Trim().ToLowerInvariant();
                                if (h.Length == 0) continue;
                                if (h != r.Zone && !h.EndsWith("." + r.Zone, StringComparison.OrdinalIgnoreCase)) continue;
                                if (!autoHosts.Contains(h)) autoHosts.Add(h);
                            }
                            if (got < 100) break;
                        }
                    }
                    catch { }
                    if (autoHosts.Count > 0)
                        Step(r, log, onStep, "发现 " + autoHosts.Count + " 个 Worker 自定义域：" + string.Join("，", autoHosts.ToArray()));

                    // 7. 验证
                    var verified = false;
                    using (var probe = HttpClientFactory.CreateNoProxy(null))
                    {
                        probe.Timeout = TimeSpan.FromSeconds(20);
                        for (int i = 0; i < 3 && !verified; i++)
                        {
                            if (i > 0) Thread.Sleep(3000);
                            try
                            {
                                var resp = probe.GetAsync(r.Upstream + "/https://api.github.com/rate_limit").Result;
                                verified = (int)resp.StatusCode == 200;
                            }
                            catch { }
                        }
                    }
                    if (!verified) { r.Error = "部署完成但验证失败：访问 " + r.Upstream + " 未返回 200（DNS 传播通常需要 1~5 分钟，可稍后重试）"; return r; }
                    Step(r, log, onStep, "验证通过：" + r.Upstream + "/https://api.github.com/rate_limit → 200");
                }

                // 8. 回填配置
                cfg.Set("cfAccountId", r.AccountId);
                cfg.CfToken = token.Trim();
                cfg.Set("githubWebProxyUpstream", r.Upstream);
                cfg.Set("probeHost", r.Host);

                var urls = cfg.List("sourceUrls", "");
                string raw = null;
                for (int i = 0; i < urls.Length; i++)
                    if (urls[i].IndexOf("raw.githubusercontent.com", StringComparison.OrdinalIgnoreCase) >= 0) raw = urls[i];
                if (raw != null)
                {
                    var next = new List<string>();
                    bool done = false;
                    for (int i = 0; i < urls.Length; i++)
                    {
                        bool isRaw = urls[i].IndexOf("raw.githubusercontent.com", StringComparison.OrdinalIgnoreCase) >= 0;
                        if (isRaw && !done)
                        {
                            next.Add(r.Upstream + "/" + raw.Trim());
                            done = true;
                        }
                        else if (!isRaw) next.Add(urls[i]);
                    }
                    cfg.Set("sourceUrls", string.Join("|", next.ToArray()));
                }

                var hosts = new List<string>(cfg.List("hostsDomains", ""));
                foreach (var h in autoHosts)
                    if (!hosts.Any(x => string.Equals(x, h, StringComparison.OrdinalIgnoreCase))) hosts.Add(h);
                if (!hosts.Any(x => string.Equals(x, r.Host, StringComparison.OrdinalIgnoreCase))) hosts.Insert(0, r.Host);
                cfg.Set("hostsDomains", string.Join("|", hosts.ToArray()));
                cfg.Save();

                Step(r, log, onStep, "配置已回填：upstream=" + r.Upstream + "，probeHost=" + r.Host);
                r.Ok = true;
                return r;
            }
            catch (Exception ex)
            {
                var msg = ex.Message;
                for (var ie = ex.InnerException; ie != null; ie = ie.InnerException) msg = msg + " <- " + ie.Message;
                r.Error = "部署异常：" + msg;
                return r;
            }
        }
    }

    internal class WizardForm : Form
    {
        private readonly Config _cfg;
        private readonly Logger _log;
        private readonly TextBox _txtDomain = new TextBox();
        private readonly TextBox _txtAccount = new TextBox();
        private readonly TextBox _txtToken = new TextBox();
        private readonly TextBox _txtRepo = new TextBox();
        private readonly TextBox _txtPat = new TextBox();
        private readonly ListBox _steps = new ListBox();
        private readonly Button _btnGo = new Button();
        private readonly Label _lblState = new Label();
        private bool _busy;
        private const string FakeMask = "********************************";

        public WizardForm(Config cfg, Logger log)
        {
            _cfg = cfg;
            _log = log;

            Text = "部署向导";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96F, 96F);
            ClientSize = new Size(620, 640);
            Icon = AppIcon.Load();

            // Token/PAT 用文本模式，已保存时显示为字面量 * 掩码
            _txtToken.UseSystemPasswordChar = false;
            _txtPat.UseSystemPasswordChar = false;
            bool hasSavedToken = _cfg.CfToken.Length > 0;
            bool hasSavedPat = _cfg.Token.Length > 0;
            if (hasSavedToken) _txtToken.Text = FakeMask;
            if (hasSavedPat) _txtPat.Text = FakeMask;
            _txtToken.Enter += delegate { if (_txtToken.Text == FakeMask) _txtToken.SelectAll(); };
            _txtToken.KeyPress += delegate { if (_txtToken.Text == FakeMask) _txtToken.Clear(); };
            _txtToken.Leave += delegate { if (hasSavedToken && _txtToken.Text.Trim().Length == 0) _txtToken.Text = FakeMask; };
            _txtPat.Enter += delegate { if (_txtPat.Text == FakeMask) _txtPat.SelectAll(); };
            _txtPat.KeyPress += delegate { if (_txtPat.Text == FakeMask) _txtPat.Clear(); };
            _txtPat.Leave += delegate { if (hasSavedPat && _txtPat.Text.Trim().Length == 0) _txtPat.Text = FakeMask; };
            _txtToken.MouseDown += delegate { if (_txtToken.Text == FakeMask) _txtToken.Clear(); };
            _txtPat.MouseDown += delegate { if (_txtPat.Text == FakeMask) _txtPat.Clear(); };

            var body = new Panel();
            body.Dock = DockStyle.Fill;
            body.Padding = new Padding(16, 12, 16, 0);
            Controls.Add(body);

            int y = 0;
            AddField(body, ref y, "CF域名", _txtDomain, "例如 example.com，会部署 gh.<域名> 作为代理出口", false);
            AddField(body, ref y, "账号 ID", _txtAccount, "控制台右侧可复制，留空则自动获取", false);
            AddField(body, ref y, "API Token", _txtToken, hasSavedToken ? "已加密保存" : "My Profile → API Tokens 新建（Workers Scripts:Edit、Zone:Read、DNS:Edit）", false);
            AddField(body, ref y, "GitHub 仓库", _txtRepo, "可选：owner/name（留空则只做 IP 优选）", false);
            AddField(body, ref y, "PAT", _txtPat, _cfg.Token.Length > 0 ? "已加密保存" : "可选：上传 IP 列表用的 GitHub Token", false);

            var lblLog = new Label();
            lblLog.Text = "部署进度";
            lblLog.AutoSize = true;
            lblLog.Location = new Point(16, y + 6);
            body.Controls.Add(lblLog);

            _steps.Location = new Point(16, y + 28);
            _steps.Size = new Size(ClientSize.Width - 48, 96);
            _steps.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _steps.BorderStyle = BorderStyle.FixedSingle;
            _steps.Font = new Font("Consolas", 9F);
            _steps.IntegralHeight = false;
            body.Controls.Add(_steps);

            var bottom = new Panel();
            bottom.Dock = DockStyle.Bottom;
            bottom.Height = 66;
            bottom.Padding = new Padding(16, 10, 16, 10);
            Controls.Add(bottom);

            _lblState.AutoSize = true;
            _lblState.Text = hasSavedToken ? "已保存 API Token，填域名后即可部署" : "填写域名和 API Token 后点「开始部署」";
            _lblState.Location = new Point(16, 20);
            bottom.Controls.Add(_lblState);

            var btnSkip = Ui.Button("稍后配置", 96);
            btnSkip.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnSkip.Location = new Point(bottom.Width - 238, 12);
            btnSkip.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            bottom.Controls.Add(btnSkip);

            _btnGo.Text = "开始部署";
            Ui.Fit(_btnGo, 110);
            _btnGo.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnGo.Location = new Point(bottom.Width - 134, 12);
            _btnGo.Click += BtnGoClick;
            bottom.Controls.Add(_btnGo);

            _txtDomain.Text = GuessDomain(cfg);
            _txtAccount.Text = cfg.Str("cfAccountId", "");
            _txtRepo.Text = RepoText(cfg);

            body.Resize += delegate
            {
                _steps.Width = body.ClientSize.Width - 32;
                _steps.Height = Math.Max(80, body.ClientSize.Height - _steps.Top - 10);
            };
        }

        private static string GuessDomain(Config cfg)
        {
            var host = cfg.Str("probeHost", "").Trim();
            var up = cfg.Str("githubWebProxyUpstream", "").Trim();
            var src = "";
            if (up.StartsWith("https://gh.", StringComparison.OrdinalIgnoreCase)) src = up.Substring("https://gh.".Length);
            else if (host.Length > 0) src = host;
            if (src.EndsWith("/")) src = src.Substring(0, src.Length - 1);
            int slash = src.IndexOf('/');
            if (slash > 0) src = src.Substring(0, slash);
            if (src.StartsWith("gh.", StringComparison.OrdinalIgnoreCase)) src = src.Substring(3);
            return src;
        }

        private static string RepoText(Config cfg)
        {
            var o = cfg.Str("repoOwner", "").Trim();
            var n = cfg.Str("repoName", "").Trim();
            if (o.Length == 0 || n.Length == 0) return "";
            return o + "/" + n;
        }

        private void AddField(Panel body, ref int y, string label, TextBox box, string hint, bool password)
        {
            var lbl = new Label();
            lbl.Text = label;
            lbl.AutoSize = true;
            lbl.Location = new Point(16, y + 14);
            body.Controls.Add(lbl);

            box.Location = new Point(120, y + 10);
            box.Width = body.ClientSize.Width - 140;
            box.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            body.Controls.Add(box);
            y += 34;

            var h = new Label();
            h.Text = hint;
            h.ForeColor = SystemColors.GrayText;
            h.AutoSize = false;
            h.Location = new Point(120, y + 12);
            h.Size = new Size(body.ClientSize.Width - 140, 30);
            h.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            body.Controls.Add(h);
            y += 44;
        }

        private void Fail(string msg)
        {
            AppendStep("! " + msg);
            _lblState.Text = msg;
            _lblState.ForeColor = Color.FromArgb(192, 57, 43);
        }

        private void AppendStep(string s)
        {
            _steps.Items.Add(s);
            _steps.TopIndex = Math.Max(0, _steps.Items.Count - 1);
        }

        private void BtnGoClick(object sender, EventArgs e)
        {
            if (_busy) return;
            var domain = _txtDomain.Text.Trim().TrimEnd('/');
            var token = _txtToken.Text.Trim();
            var pat = _txtPat.Text.Trim();
            if (token == FakeMask) token = "";
            if (pat == FakeMask) pat = "";
            var typedToken = token.Length > 0;
            var typedPat = pat.Length > 0;
            if (token.Length == 0) token = _cfg.CfToken;
            if (pat.Length == 0) pat = _cfg.Token;
            if (domain.Length == 0) { Fail("先填写 CF域名"); return; }
            if (token.Length == 0) { Fail("先填写 API Token"); return; }
            // 输入的 Token / PAT 立刻 DPAPI 加密写入 config.ini，部署失败也不会丢
            try
            {
                if (typedToken) _cfg.CfToken = token;
                if (typedPat) _cfg.Token = pat;
            }
            catch { }

            _busy = true;
            _btnGo.Enabled = false;
            _steps.Items.Clear();
            _lblState.Text = "部署中，请稍候…";
            _lblState.ForeColor = SystemColors.ControlText;

            var account = _txtAccount.Text.Trim();
            var repo = _txtRepo.Text.Trim();

            Task.Factory.StartNew(delegate
            {
                CfDeploy.Result r;
                try
                {
                    r = CfDeploy.Run(_cfg, _log, account, token, domain, CfDeploy.WorkerName(), delegate(string s)
                    {
                        BeginInvoke((Action)delegate { AppendStep("  " + s); });
                    });
                }
                catch (Exception ex)
                {
                    r = new CfDeploy.Result();
                    r.Error = ex.Message;
                }

                if (r.Ok)
                {
                    try
                    {
                        _cfg.Set("cfWizardDone", "true");
                        _cfg.Set("githubWebProxy", "true");
                        if (repo.Length > 0)
                        {
                            var parts = repo.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
                            if (parts.Length >= 2) { _cfg.Set("repoOwner", parts[0]); _cfg.Set("repoName", parts[1]); }
                        }
                        if (pat.Length > 0) _cfg.Token = pat;
                        _cfg.Save();
                    }
                    catch { }
                }

                BeginInvoke((Action)delegate
                {
                    _busy = false;
                    _btnGo.Enabled = true;
                    if (r.Ok)
                    {
                        _lblState.Text = "部署完成：" + r.Upstream;
                        _lblState.ForeColor = Color.FromArgb(20, 130, 60);
                        AppendStep("完成，配置已写入");
                        MessageBox.Show(this, "部署完成。\n\nGitHub 代理： " + r.Upstream + "\n\n可以开始使用了。", "部署向导");
                        DialogResult = DialogResult.OK;
                        Close();
                    }
                    else
                    {
                        _lblState.Text = "部署失败";
                        _lblState.ForeColor = Color.FromArgb(192, 57, 43);
                        AppendStep("失败：" + r.Error);
                        MessageBox.Show(this, r.Error, "部署失败");
                    }
                });
            });
        }
    }

    internal class SettingsForm : Form
    {
        private readonly Config _cfg;
        private readonly Logger _log;
        private readonly List<KeyValuePair<string, Control>> _edits = new List<KeyValuePair<string, Control>>();
        private TextBox _txtSource;
        private TextBox _txtHosts;
        private TextBox _txtToken;
        private TextBox _txtRepo;
        private TextBox _txtBranch;
        private const string FakeMask = "********************************";
        public bool ProxyChanged { get; private set; }

        public SettingsForm(Config cfg, Logger log)
        {
            _cfg = cfg;
            _log = log;

            Text = "配置";
            ClientSize = new Size(760, 740);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96F, 96F);
            try { Icon = AppIcon.Load(); } catch { }
            Load += delegate
            {
                try
                {
                    var wa = Screen.FromControl(this).WorkingArea;
                    if (Height > wa.Height - 40) Height = Math.Max(480, wa.Height - 40);
                }
                catch { }
            };

            var panel = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(24, 20, 24, 16) };

            var table = new TableLayoutPanel();
            table.Dock = DockStyle.Top;
            table.AutoSize = true;
            table.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            table.ColumnCount = 2;
            table.Padding = new Padding(0);
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            _txtRepo = AddRow(table, "发布仓库", RepoText(), null, 1, false);
            AddSpan(table, "格式：owner/name，例如 example/best-cf-ip");
            _txtBranch = AddRow(table, "分支", _cfg.Str("repoBranch", "main"), null, 1, false);
            _txtToken = AddRow(table, "PAT", "", null, 1, false,
                _cfg.Token.Length > 0 ? "已加密保存" : "留空不修改", true);
            if (_cfg.Token.Length > 0)
            {
                _txtToken.Text = FakeMask;
                _txtToken.Enter += delegate { if (_txtToken.Text == FakeMask) _txtToken.SelectAll(); };
                _txtToken.KeyPress += delegate { if (_txtToken.Text == FakeMask) _txtToken.Clear(); };
                _txtToken.MouseDown += delegate { if (_txtToken.Text == FakeMask) _txtToken.Clear(); };
                _txtToken.Leave += delegate { if (_txtToken.Text.Trim().Length == 0) _txtToken.Text = FakeMask; };
            }
            _txtSource = AddRow(table, "数据源", string.Join(Environment.NewLine, _cfg.List("sourceUrls", "")), null, 4, false, "每行一个");
            _txtSource.Margin = new Padding(0, 10, 0, 0);
            _txtHosts = AddRow(table, "加速域名", string.Join(Environment.NewLine, _cfg.List("hostsDomains", "")), null, 3, false, "每行一个，CF上配置的域名");
            _txtHosts.Margin = new Padding(0, 10, 0, 0);
            AddRow(table, "Cloudflare探测域名", _cfg.Str("probeHost", ""), "probeHost", 1, false);
            AddRow(table, "GitHub校验路径", _cfg.Str("githubCheckPath", "https://api.github.com/rate_limit"), "githubCheckPath", 1, false);
            AddInlineMixed(table,
                new string[] { "检测并发", "复测并发", "定时（分钟）" },
                new string[] { "concurrency", "round2Concurrency", "intervalMinutes" },
                new string[] { _cfg.Str("concurrency", "16"), _cfg.Str("round2Concurrency", "8"), _cfg.Str("intervalMinutes", "60") },
                new int[] { 64, 64, 64 },
                new string[] { "写 hosts", "校验 hosts" },
                new string[] { "hostsEnabled", "hostsVerify" });

            panel.Controls.Add(table);

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 74, Padding = new Padding(24, 16, 24, 16) };

            var left = new FlowLayoutPanel();
            left.Dock = DockStyle.Left;
            left.AutoSize = true;
            left.WrapContents = false;
            var btnProxy = Ui.Button("代理设置…", 110);
            btnProxy.Click += delegate
            {
                using (var dlg = new ProxySettingsForm(_cfg, _log))
                {
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;
                    ProxyChanged = true;
                    try { _log.Write("[设置] 代理模式 " + dlg.Mode + "，勾选域名 " + dlg.SelectedCount + " 个"); } catch { }
                }
            };
            left.Controls.Add(btnProxy);

            var btnWizard = Ui.Button("部署向导…", 110);
            btnWizard.Click += delegate
            {
                using (var wiz = new WizardForm(_cfg, _log))
                {
                    if (wiz.ShowDialog(this) != DialogResult.OK) return;
                    try { _log.Write("[设置] 部署向导完成"); } catch { }
                }
            };
            left.Controls.Add(btnWizard);
            bottom.Controls.Add(left);

            var right = new FlowLayoutPanel();
            right.Dock = DockStyle.Right;
            right.AutoSize = true;
            right.WrapContents = false;
            right.FlowDirection = FlowDirection.RightToLeft;
            var ok = Ui.Button("保存", 92);
            ok.Click += delegate { SaveAll(); };
            var cancel = Ui.Button("取消", 92);
            cancel.DialogResult = DialogResult.Cancel;
            right.Controls.Add(ok);
            right.Controls.Add(cancel);
            bottom.Controls.Add(right);

            Controls.Add(panel);
            Controls.Add(bottom);
            AcceptButton = ok;
            CancelButton = cancel;
        }

        private string RepoText()
        {
            var owner = _cfg.Str("repoOwner", "");
            var name = _cfg.Str("repoName", "");
            var repo = owner;
            if (name.Length > 0) repo = owner.Length > 0 ? owner + "/" + name : name;
            return repo;
        }

        private TextBox AddRow(TableLayoutPanel table, string label, string value, string key, int lines, bool password)
        {
            return AddRow(table, label, value, key, lines, password, null);
        }

        private TextBox AddRow(TableLayoutPanel table, string label, string value, string key, int lines, bool password, string hint)
        {
            return AddRow(table, label, value, key, lines, password, hint, false);
        }

        private TextBox AddRow(TableLayoutPanel table, string label, string value, string key, int lines, bool password, string hint, bool hintInline)
        {
            int row = table.RowCount;
            table.RowCount = row + 1;
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            if (hint != null)
            {
                var stack = new FlowLayoutPanel();
                stack.FlowDirection = hintInline ? FlowDirection.LeftToRight : FlowDirection.TopDown;
                stack.WrapContents = false;
                stack.AutoSize = true;
                stack.AutoSizeMode = AutoSizeMode.GrowAndShrink;
                stack.Anchor = AnchorStyles.Left;
                stack.Margin = new Padding(0, 12, 24, 12);

                var lblTop = new Label();
                lblTop.Text = label;
                lblTop.AutoSize = true;
                lblTop.Margin = hintInline ? new Padding(0, 0, 0, 0) : new Padding(0, 0, 0, 2);

                var lblHint = new Label();
                lblHint.Text = hint;
                lblHint.AutoSize = true;
                lblHint.ForeColor = SystemColors.GrayText;
                lblHint.MaximumSize = hintInline ? new Size(0, 0) : new Size(190, 0);
                lblHint.Margin = hintInline
                    ? new Padding(10, 0, 0, 0)
                    : new Padding(0, Math.Max(2, lblHint.Font.Height / 2), 0, 0);

                stack.Controls.Add(lblTop);
                stack.Controls.Add(lblHint);
                table.Controls.Add(stack, 0, row);
            }
            else
            {
                var lbl = new Label();
                lbl.Text = label;
                lbl.AutoSize = true;
                lbl.Anchor = AnchorStyles.Left;
                lbl.Margin = new Padding(0, 12, 24, 12);
                table.Controls.Add(lbl, 0, row);
            }

            var tb = new TextBox();
            tb.Text = value;
            tb.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            tb.Margin = new Padding(0, 10, 0, 12);
            if (lines > 1)
            {
                tb.Multiline = true;
                tb.ScrollBars = ScrollBars.Vertical;
                tb.AcceptsReturn = true;
                                tb.Height = (int)Math.Round(tb.Font.Height * 1.45 * lines) + 10;
                }
            if (password) tb.UseSystemPasswordChar = true;
            table.Controls.Add(tb, 1, row);
            if (lines > 1) SlimScroll.Attach(tb);
            if (key != null) _edits.Add(new KeyValuePair<string, Control>(key, tb));
            return tb;
        }

        private void AddSpan(TableLayoutPanel table, string text)
        {
            AddSpan(table, text, new Padding(0, 0, 0, 16));
        }

        private void AddSpan(TableLayoutPanel table, string text, Padding margin)
        {
            if (text == null) return;
            int row = table.RowCount;
            table.RowCount = row + 1;
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var lbl = new Label();
            lbl.Text = text;
            lbl.AutoSize = true;
            lbl.ForeColor = SystemColors.GrayText;
            lbl.Margin = margin;
            table.Controls.Add(lbl, 0, row);
            table.SetColumnSpan(lbl, 2);
        }

        private CheckBox AddCheck(TableLayoutPanel table, string label, string key)
        {
            int row = table.RowCount;
            table.RowCount = row + 1;
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var chk = new CheckBox();
            chk.Text = label;
            chk.AutoSize = true;
            chk.Checked = _cfg.Bool(key, false);
            chk.Margin = new Padding(0, 8, 0, 14);
            table.Controls.Add(chk, 1, row);
            _edits.Add(new KeyValuePair<string, Control>(key, chk));
            return chk;
        }

        private void AddInlineInputs(TableLayoutPanel table, string[] labels, string[] keys, string[] values, int[] widths)
        {
            int row = table.RowCount;
            table.RowCount = row + 1;
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var flow = new FlowLayoutPanel();
            flow.FlowDirection = FlowDirection.LeftToRight;
            flow.WrapContents = false;
            flow.AutoSize = true;
            flow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            flow.Anchor = AnchorStyles.Left;
            flow.Margin = new Padding(0, 10, 0, 10);

            for (int i = 0; i < labels.Length; i++)
            {
                var lb = new Label();
                lb.Text = labels[i];
                lb.AutoSize = true;
                lb.Margin = new Padding(i == 0 ? 0 : 22, 8, 8, 0);

                var tb = new TextBox();
                tb.Text = values[i];
                tb.Width = widths[i];
                tb.Margin = new Padding(0, 5, 0, 0);

                flow.Controls.Add(lb);
                flow.Controls.Add(tb);
                if (keys[i] != null) _edits.Add(new KeyValuePair<string, Control>(keys[i], tb));
            }

            table.Controls.Add(flow, 0, row);
            table.SetColumnSpan(flow, 2);
        }

        private void AddInlineMixed(TableLayoutPanel table, string[] labels, string[] keys, string[] values, int[] widths,
            string[] checkLabels, string[] checkKeys)
        {
            int row = table.RowCount;
            table.RowCount = row + 1;
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var flow = new FlowLayoutPanel();
            flow.FlowDirection = FlowDirection.LeftToRight;
            flow.WrapContents = true;
            flow.AutoSize = true;
            flow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            flow.MaximumSize = new Size(Math.Max(200, ClientSize.Width - 48), 0);
            flow.Anchor = AnchorStyles.Left;
            flow.Margin = new Padding(0, 10, 0, 10);

            for (int i = 0; i < labels.Length; i++)
            {
                var lb = new Label();
                lb.Text = labels[i];
                lb.AutoSize = true;
                lb.Margin = new Padding(i == 0 ? 0 : 16, 8, 6, 0);

                var tb = new TextBox();
                tb.Text = values[i];
                tb.Width = widths[i];
                tb.Margin = new Padding(0, 5, 0, 0);

                flow.Controls.Add(lb);
                flow.Controls.Add(tb);
                if (keys[i] != null) _edits.Add(new KeyValuePair<string, Control>(keys[i], tb));
            }

            for (int i = 0; i < checkLabels.Length; i++)
            {
                var chk = new CheckBox();
                chk.Text = checkLabels[i];
                chk.AutoSize = true;
                chk.Checked = _cfg.Bool(checkKeys[i], false);
                chk.Margin = new Padding(i == 0 ? 18 : 16, 10, 0, 0);

                flow.Controls.Add(chk);
                _edits.Add(new KeyValuePair<string, Control>(checkKeys[i], chk));
            }

            table.Controls.Add(flow, 0, row);
            table.SetColumnSpan(flow, 2);
        }

        private void AddInlineChecks(TableLayoutPanel table, string[] labels, string[] keys)
        {
            int row = table.RowCount;
            table.RowCount = row + 1;
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var flow = new FlowLayoutPanel();
            flow.FlowDirection = FlowDirection.LeftToRight;
            flow.WrapContents = false;
            flow.AutoSize = true;
            flow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            flow.Anchor = AnchorStyles.Left;
            flow.Margin = new Padding(0, 8, 0, 12);

            for (int i = 0; i < labels.Length; i++)
            {
                var chk = new CheckBox();
                chk.Text = labels[i];
                chk.AutoSize = true;
                chk.Checked = _cfg.Bool(keys[i], false);
                chk.Margin = new Padding(i == 0 ? 0 : 26, 4, 0, 0);

                flow.Controls.Add(chk);
                _edits.Add(new KeyValuePair<string, Control>(keys[i], chk));
            }

            table.Controls.Add(flow, 0, row);
            table.SetColumnSpan(flow, 2);
        }

        private void SaveAll()
        {
            try
            {
                var repo = _txtRepo.Text.Trim();
                if (repo.Length > 0)
                {
                    int slash = repo.IndexOf('/');
                    if (slash > 0)
                    {
                        _cfg.Set("repoOwner", repo.Substring(0, slash).Trim());
                        _cfg.Set("repoName", repo.Substring(slash + 1).Trim());
                    }
                    else
                    {
                        _cfg.Set("repoName", repo);
                    }
                }
                var branch = _txtBranch.Text.Trim();
                if (branch.Length > 0) _cfg.Set("repoBranch", branch);

                foreach (var kv in _edits)
                {
                    var tb = kv.Value as TextBox;
                    if (tb != null) { _cfg.Set(kv.Key, tb.Text.Trim()); continue; }
                    var cb = kv.Value as CheckBox;
                    if (cb != null) _cfg.Set(kv.Key, cb.Checked ? "true" : "false");
                }

                var src = new List<string>();
                foreach (var line in _txtSource.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var s = line.Trim();
                    if (s.Length > 0) src.Add(s);
                }
                if (src.Count > 0) _cfg.Set("sourceUrls", string.Join("|", src.ToArray()));

                var hd = new List<string>();
                foreach (var line in _txtHosts.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var s = line.Trim();
                    if (s.Length > 0 && !hd.Contains(s)) hd.Add(s);
                }
                _cfg.Set("hostsDomains", string.Join("|", hd.ToArray()));

                var token = _txtToken.Text.Trim();
                if (token == FakeMask) token = "";
                if (token.Length > 0) _cfg.Token = token;

                _cfg.Save();
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "保存失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }

    // 代理域名勾选 / 模式 / 系统代理
    internal class ProxySettingsForm : Form
    {
        private readonly Config _cfg;
        private readonly CheckedListBox _list = new CheckedListBox();
        private readonly ComboBox _mode = new ComboBox();
        private readonly TextBox _txtChain = new TextBox();
        private readonly CheckBox _chkSystem = new CheckBox();
        private static readonly string[] ModeKeys = { "proxy", "hosts", "both" };

        public string Mode { get; private set; }

        public bool UseSystemProxy { get { return _chkSystem.Checked; } }

        public int SelectedCount
        {
            get { return _list.CheckedItems.Count; }
        }

        private static Label Hint(string text)
        {
            var l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.ForeColor = SystemColors.GrayText;
            l.Margin = new Padding(0, 0, 0, 8);
            return l;
        }

        private static Label Caption(string text)
        {
            var l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.Anchor = AnchorStyles.Left;
            l.Margin = new Padding(0, 0, 14, 0);
            return l;
        }

        public ProxySettingsForm(Config cfg, Logger log)
        {
            _cfg = cfg;
            Text = "代理设置";
            ClientSize = new Size(660, 860);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96F, 96F);
            try { Icon = AppIcon.Load(); } catch { }
            Load += delegate
            {
                var wa = Screen.FromControl(this).WorkingArea;
                if (Height > wa.Height - 40) Height = Math.Max(520, wa.Height - 40);
            };

            var body = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(20, 16, 20, 8) };

            var table = new TableLayoutPanel();
            table.Dock = DockStyle.Top;
            table.AutoSize = true;
            table.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            table.ColumnCount = 2;
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            int row = 0;

            var lblTop = Hint("勾选的域名走代理（经部署的 Worker 上游），不勾选的走直连：");
            table.Controls.Add(lblTop, 0, row);
            table.SetColumnSpan(lblTop, 2);
            row++;

            _list.CheckOnClick = true;
            _list.Font = new Font("Consolas", 9F);
            _list.IntegralHeight = false;
            _list.Dock = DockStyle.Fill;
            _list.Height = 500;
            _list.Margin = new Padding(0, 0, 0, 10);
            var active = GitHubWebProxy.ActiveDomains(cfg);
            foreach (var d in GitHubWebProxy.Known)
            {
                int i = _list.Items.Add(d);
                if (active.Contains(d)) _list.SetItemChecked(i, true);
            }
            table.Controls.Add(_list, 0, row);
            table.SetColumnSpan(_list, 2);
            row++;

            var selRow = new FlowLayoutPanel();
            selRow.AutoSize = true;
            selRow.WrapContents = false;
            selRow.Margin = new Padding(0, 0, 0, 12);
            var btnAll = Ui.Button("全选", 78);
            btnAll.Click += delegate { for (int i = 0; i < _list.Items.Count; i++) _list.SetItemChecked(i, true); };
            var btnNone = Ui.Button("全不选", 88);
            btnNone.Click += delegate { for (int i = 0; i < _list.Items.Count; i++) _list.SetItemChecked(i, false); };
            selRow.Controls.Add(btnAll);
            selRow.Controls.Add(btnNone);
            table.Controls.Add(selRow, 0, row);
            table.SetColumnSpan(selRow, 2);
            row++;

            table.Controls.Add(Caption("模式"), 0, row);
            _mode.DropDownStyle = ComboBoxStyle.DropDownList;
            _mode.Dock = DockStyle.Fill;
            _mode.Margin = new Padding(0, 6, 0, 8);
            _mode.Items.Add("proxy（不写 hosts，系统代理指向 127.0.0.1:8080）");
            _mode.Items.Add("hosts（把域名指向 127.0.0.1）");
            _mode.Items.Add("both（两者都用）");
            int cur = Array.IndexOf(ModeKeys, GitHubWebProxy.Mode(cfg));
            _mode.SelectedIndex = cur < 0 ? 0 : cur;
            table.Controls.Add(_mode, 1, row);
            row++;

            table.Controls.Add(Caption("链式代理"), 0, row);
            var chainCell = new FlowLayoutPanel();
            chainCell.AutoSize = true;
            chainCell.WrapContents = false;
            chainCell.Dock = DockStyle.Fill;
            chainCell.Margin = new Padding(0, 6, 0, 8);
            _txtChain.Width = 320;
            _txtChain.Margin = new Padding(0, 4, 12, 0);
            _txtChain.Text = cfg.Str("githubChainProxy", "");
            var lblChainHint = Hint("下级代理，留空=直连");
            lblChainHint.Margin = new Padding(0, 8, 0, 0);
            chainCell.Controls.Add(_txtChain);
            chainCell.Controls.Add(lblChainHint);
            table.Controls.Add(chainCell, 1, row);
            row++;

            _chkSystem.Text = "同时设置 Windows 系统代理";
            _chkSystem.AutoSize = true;
            _chkSystem.Margin = new Padding(0, 8, 0, 8);
            _chkSystem.Checked = cfg.Bool("githubWebProxySystemProxy", true);
            table.Controls.Add(_chkSystem, 0, row);
            table.SetColumnSpan(_chkSystem, 2);
            row++;

            body.Controls.Add(table);
            Controls.Add(body);

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 64, Padding = new Padding(20, 12, 20, 12) };
            var right = new FlowLayoutPanel();
            right.Dock = DockStyle.Right;
            right.AutoSize = true;
            right.WrapContents = false;
            right.FlowDirection = FlowDirection.RightToLeft;

            var ok = Ui.Button("确定", 92);
            ok.Click += delegate
            {
                var picked = new List<string>();
                foreach (var o in _list.CheckedItems) picked.Add(o.ToString());
                _cfg.Set("githubProxyDomains", string.Join("|", picked.ToArray()));
                Mode = ModeKeys[Math.Max(0, _mode.SelectedIndex)];
                _cfg.Set("githubWebProxyMode", Mode);
                _cfg.Set("githubWebProxySystemProxy", _chkSystem.Checked ? "true" : "false");
                _cfg.Set("githubChainProxy", _txtChain.Text.Trim());
                try { _cfg.Save(); } catch (Exception ex) { try { if (log != null) log.Write("[设置] 保存失败: " + ex.Message); } catch { } }
                DialogResult = DialogResult.OK;
                Close();
            };
            var cancel = Ui.Button("取消", 92);
            cancel.DialogResult = DialogResult.Cancel;
            right.Controls.Add(ok);
            right.Controls.Add(cancel);
            bottom.Controls.Add(right);
            Controls.Add(bottom);

            AcceptButton = ok;
            CancelButton = cancel;
        }
    }
}
