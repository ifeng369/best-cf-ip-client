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
            bool removed = false;
            if (File.Exists(path))
            {
                foreach (var raw in File.ReadAllLines(path, Encoding.UTF8))
                {
                    var line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                    if (line.StartsWith("[")) continue;
                    var i = line.IndexOf('=');
                    if (i <= 0) continue;
                    var key = line.Substring(0, i).Trim();
                    if (IsLegacyGitHubKey(key)) { removed = true; continue; }
                    cfg._items.Add(new KeyValuePair<string, string>(key, line.Substring(i + 1).Trim()));
                }
                if (removed) { try { cfg.Save(); } catch { } }
            }
            return cfg;
        }

        private static bool IsLegacyGitHubKey(string key)
        {
            if (key.StartsWith("github", StringComparison.OrdinalIgnoreCase)) return true;
            switch (key.ToLowerInvariant())
            {
                case "cfaccountid":
                case "cftokendpapi":
                case "cfwizarddone":
                    return true;
            }
            return false;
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
            d["sourceUrls"] = "https://cdn.jsdelivr.net/gh/LancelotRar/best-cf-ips@main/best-cf-ip-scanned-top200.txt";
            d["probeHost"] = "speed.cloudflare.com";
            d["probePath"] = "/cdn-cgi/trace";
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
            d["speedTestPath"] = "/__down?bytes=1048576";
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
                string curIp = StateStore.BestIp();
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
                if (good.Count < minPass) throw new Exception("达标 IP 只有 " + good.Count + " 个（阈值 " + minPass + "），本轮作废，不更新 hosts");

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
                        r.PublishState = await PublishBoth(cfg, chosen, chosen, r, log).ConfigureAwait(false);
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
        // 提交优选结果到 best-cf-ip.txt
        public static async Task<string> PublishBoth(Config cfg, List<ProbeResult> r1pass, List<ProbeResult> r2pass, RunResult r, Logger log)
        {
            string st = await GitHub.PublishFile(cfg, "best-cf-ip.txt", Compose(r1pass, DateTime.Now), log).ConfigureAwait(false);
            if (r != null) r.Published = st == "pushed" ? 1 : 0;
            return st;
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
            if (Regex.IsMatch(err, @"\b403\b")) return "403";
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
                var path = cfg.Str("speedTestPath", "/__down?bytes=1048576");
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
                        var path = cfg.Str("probePath", "/cdn-cgi/trace");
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
                        var cm = Regex.Match(body, "colo=([A-Za-z0-9]+)");
                        if (!cm.Success) throw new Exception("响应内容不含 colo");
                        res.Colo = cm.Groups[1].Value.ToUpperInvariant();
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
            using (var http = HttpClientFactory.CreateNoProxy())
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
        public static HttpClient CreateNoProxy()
        {
            return Create(true, null);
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
            return Create(true, token);
        }

        private static HttpClient Create(bool noProxy, string token)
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

        /// <summary>清理旧版本遗留的 GitHub hosts 块。</summary>
        public static void RemoveLegacyGitHubBlocks(Logger log)
        {
            try
            {
                var path = HostsPath;
                Encoding enc;
                string text;
                if (!TryRead(path, out text, out enc)) return;
                string next = text;
                string[] blocks = {
                    "github-hosts managed",
                    "github direct managed",
                    "github web proxy managed"
                };
                foreach (var name in blocks)
                {
                    var re = new Regex("(?m)^[ \\t]*#\\s*>>>\\s*" + Regex.Escape(name) +
                                       @"[^\r\n]*[\s\S]*?^[ \t]*#\s*<<<\s*" + Regex.Escape(name) + @"[^\r\n]*(\r?\n)?");
                    next = re.Replace(next, "");
                }
                if (next == text) return;
                Backup(path, log);
                File.WriteAllText(path, next.TrimEnd('\r', '\n') + "\r\n", enc);
                FlushDns();
                log.Write("hosts: 已清理旧版 GitHub 记录");
            }
            catch (Exception ex) { log.Write("[warn] 清理 hosts 失败: " + ex.Message); }
        }

        private static bool Verify(string domain)
        {
            // 只验证“该 IP 能否正常服务这个域名”：走边缘的 /cdn-cgi/trace，避免复杂响应造成误判。
            try
            {
                using (var http = HttpClientFactory.CreateNoProxy())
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
        private readonly Button _btnConfig = new Button();
        private readonly Button _btnLogs = new Button();
        private readonly Button _btnHosts = new Button();
        private readonly CheckBox _chkStartup = new CheckBox();
        private readonly System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer();
        private readonly NotifyIcon _tray = new NotifyIcon();
        private DateTime _nextRun = DateTime.MinValue;
        private bool _busy;
        private bool _reallyExit;
        private int _speedGen;
        private RunResult _lastResult;
        private Font _boldFont;
        private int _gridMenuRow = -1;
        private string _ipLabelBase = "";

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

            _btnProbe.Click += BtnProbeClick;
            _btnConfig.Click += delegate { OpenConfig(); };
            _btnLogs.Click += delegate { Process.Start("explorer.exe", Path.GetDirectoryName(_logPath())); };
            _btnHosts.Click += delegate { OpenHostsForm(); };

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
            SlimScroll.Attach(_txtLog);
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
            miHost.Click += delegate { SetRowAsHostIp(_gridMenuRow); };
            gridMenu.Items.Add(miHost);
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
            _gridTip.SetToolTip(_grid, "双击任意一行：把该 IP 写入 hosts；右键：设为 hosts IP");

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
                CheckPublishConfig();
                ScheduleNext();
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
            }
        }

        private void OpenHostsForm()
        {
            using (var dlg = new HostsForm(_cfg, _log))
            {
                dlg.ShowDialog(this);
            }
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

                string bestIp, bestScore, bestColo, hostsIp, cand, r1, r2, when, okStr, errStr;
                string pub;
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
                _lblInfo.Text = "上次: 候选 " + (cand ?? "0") + " / 一轮 " + (r1 ?? "0") + " / 二轮 " + (r2 ?? "0");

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
                var green = Color.FromArgb(20, 130, 60);
                if (_boldFont == null) _boldFont = new Font(_grid.Font, FontStyle.Bold);
                foreach (DataGridViewRow row in _grid.Rows)
                {
                    var ip = row.Cells[1].Value as string;
                    bool inHosts = ip != null && ip.Length > 0 && ips.Contains(ip);
                    row.DefaultCellStyle.ForeColor = inHosts ? green : SystemColors.ControlText;
                    row.DefaultCellStyle.Font = inHosts ? _boldFont : null;
                    row.DefaultCellStyle.SelectionForeColor = inHosts ? Color.White : SystemColors.HighlightText;
                    row.Tag = inHosts ? "host" : null;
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

                var color = Color.FromArgb(20, 130, 60);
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
            _lblIp.Text = _ipLabelBase;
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
                        var st = Pipeline.PublishBoth(_cfg, sortedTop, sortedTop, r, _log).GetAwaiter().GetResult();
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

            if (!dry) { try { HostsManager.RemoveLegacyGitHubBlocks(log); } catch { } }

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
            AddRow(table, "Cloudflare探测域名", _cfg.Str("probeHost", "speed.cloudflare.com"), "probeHost", 1, false);
            AddRow(table, "测速路径", _cfg.Str("speedTestPath", "/__down?bytes=1048576"), "speedTestPath", 1, false);
            AddInlineMixed(table,
                new string[] { "检测并发", "复测并发", "定时（分钟）" },
                new string[] { "concurrency", "round2Concurrency", "intervalMinutes" },
                new string[] { _cfg.Str("concurrency", "16"), _cfg.Str("round2Concurrency", "8"), _cfg.Str("intervalMinutes", "60") },
                new int[] { 64, 64, 64 },
                new string[] { "写 hosts", "校验 hosts" },
                new string[] { "hostsEnabled", "hostsVerify" });

            panel.Controls.Add(table);

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 74, Padding = new Padding(24, 16, 24, 16) };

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


}
