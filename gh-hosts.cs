// GitHub hosts 直连（独立应用，可单独运行，也可被 cfip-client 调用）
// 与 cfip-client 共用同一套探测/写入代码，只是换了一个入口和界面。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CfipClient
{
    internal static class GhProgram
    {
        [STAThread]
        private static int Main(string[] args)
        {
            var dir = Path.GetDirectoryName(Application.ExecutablePath);
            var cfgPath = Path.Combine(dir, "config.ini");
            var cfg = File.Exists(cfgPath) ? Config.Load(cfgPath) : Config.CreateDefault(cfgPath);
            var logDir = Path.Combine(dir, "logs");
            Logger.Prune(logDir, cfg.Int("logKeepDays", 14));
            var log = new Logger(Path.Combine(logDir, "gh-hosts-" + DateTime.Now.ToString("yyyyMMdd") + ".log"));

            int conc = Math.Max(8, cfg.Int("githubConcurrency", 6));
            int minThreads, minIo;
            ThreadPool.GetMinThreads(out minThreads, out minIo);
            ThreadPool.SetMinThreads(Math.Max(minThreads, conc + 16), Math.Max(minIo, conc + 16));

            bool headless = args.Any(a => string.Equals(a, "--gh", StringComparison.OrdinalIgnoreCase) ||
                                          string.Equals(a, "--once", StringComparison.OrdinalIgnoreCase));
            if (headless)
            {
                AttachConsole(-1);
                var g = GitHubHosts.Run(cfg, log);
                Console.WriteLine("");
                Console.WriteLine("[gh] ok=" + g.Ok + " domains=" + g.Map.Count + "/" + g.Domains +
                                  " changed=" + g.HostsChanged + " msg=" + g.Message);
                foreach (var kv in g.Map) Console.WriteLine("  " + kv.Value + " " + kv.Key);
                if (!g.Ok) Console.WriteLine("[error] " + g.Error);
                return g.Ok ? 0 : 1;
            }

            bool fromCfip = args.Any(a => string.Equals(a, "--from-cfip", StringComparison.OrdinalIgnoreCase));
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new GhMainForm(cfg, log, fromCfip));
            return 0;
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int processId);
    }

    internal class GhMainForm : Form
    {
        private const string StartupValueName = "gh-hosts";

        private readonly Config _cfg;
        private readonly Logger _log;
        private readonly DataGridView _grid = new DataGridView();
        private readonly Button _btnUpdate = new Button();
        private readonly Button _btnHostsFile = new Button();
        private readonly CheckBox _chkStartup = new CheckBox();
        private readonly Label _lblStatus = new Label();
        private readonly NotifyIcon _tray = new NotifyIcon();
        private readonly bool _fromCfip;
        private bool _reallyExit;
        private readonly System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer();
        private readonly Label _lblState = new Label();
        private readonly Label _lblNext = new Label();
        private readonly System.Windows.Forms.Timer _tick = new System.Windows.Forms.Timer();
        private int _ghMin;
        private DateTime _nextRun = DateTime.MinValue;
        private bool _busy;
        private bool _detecting;
        private int _measureCount;
        private DateTime _lastMeasureEnd = DateTime.MinValue;
        private readonly Dictionary<string, int> _failStreak = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, DateTime> _lastFailAt = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

        private static readonly string[] Cols = { "序号", "域名", "IP", "延迟", "状态" };
        private static readonly int[] Weights = { 8, 34, 22, 16, 12 };

        public GhMainForm(Config cfg, Logger log, bool fromCfip)
        {
            _cfg = cfg;
            _log = log;
            _fromCfip = fromCfip;

            Text = "GitHub Hosts 直连";
            ClientSize = new Size(880, 580);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96F, 96F);
            Icon = AppIcon.Load();

            _grid.Dock = DockStyle.Fill;
            _grid.AllowUserToAddRows = false;
            _grid.AllowUserToDeleteRows = false;
            _grid.AllowUserToResizeRows = false;
            _grid.AllowUserToResizeColumns = false;
            _grid.ReadOnly = true;
            _grid.RowHeadersVisible = false;
            _grid.MultiSelect = false;
            _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            _grid.BorderStyle = BorderStyle.None;
            _grid.BackgroundColor = Color.White;
            _grid.ColumnHeadersDefaultCellStyle.Padding = new Padding(0);
            _grid.ColumnHeadersDefaultCellStyle.Padding = new Padding(6, 0, 6, 0);
            _grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(248, 249, 251);
            _grid.CellDoubleClick += GridCellDoubleClick;
            _grid.RowTemplate.Height = _grid.Font.Height + 12;
            _grid.ColumnHeadersDefaultCellStyle.Font =
                new Font(_grid.Font.FontFamily, _grid.Font.Size, FontStyle.Bold);
            _grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
            for (int i = 0; i < Cols.Length; i++)
            {
                var col = new DataGridViewTextBoxColumn();
                col.HeaderText = Cols[i];
                col.Name = Cols[i];
                col.FillWeight = Weights[i];
                col.SortMode = DataGridViewColumnSortMode.NotSortable;
                _grid.Columns.Add(col);
            }

            var bottom = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                Height = 52,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Padding = new Padding(10, 8, 10, 4)
            };

            _btnUpdate.Text = "检测";
            _btnUpdate.Size = new Size(96, 32);
            _btnUpdate.Margin = new Padding(0, 0, 8, 0);
            _btnUpdate.Click += BtnUpdateClick;

            _btnHostsFile.Text = "打开 hosts";
            _btnHostsFile.Size = new Size(96, 32);
            _btnHostsFile.Margin = new Padding(0, 0, 8, 0);
            _btnHostsFile.Click += delegate
            {
                try { System.Diagnostics.Process.Start("notepad.exe", HostsManager.HostsPath); } catch { }
            };

            _chkStartup.Text = "开机启动";
            _chkStartup.AutoSize = true;
            _chkStartup.Margin = new Padding(4, 9, 0, 0);
            _chkStartup.Checked = StartupManager.IsEnabled(StartupValueName);
            _chkStartup.Visible = !fromCfip;
            _chkStartup.Click += BtnStartupClick;

            _lblStatus.AutoSize = true;
            _lblStatus.Margin = new Padding(12, 11, 0, 0);
            _lblStatus.Text = "共 0 条";

            bottom.Controls.Add(_btnUpdate);
            bottom.Controls.Add(_btnHostsFile);
            bottom.Controls.Add(_chkStartup);
            bottom.Controls.Add(_lblStatus);

            var top = new Panel { Dock = DockStyle.Top, Height = 62, Padding = new Padding(12, 8, 12, 4) };
            _lblState.AutoSize = true;
            _lblState.Location = new Point(12, 8);
            _lblState.Text = "状态: 就绪";
            _lblNext.AutoSize = true;
            _lblNext.Location = new Point(12, 34);
            _lblNext.ForeColor = SystemColors.GrayText;
            _lblNext.Text = "下次运行: —";
            top.Controls.Add(_lblState);
            top.Controls.Add(_lblNext);

            Controls.Add(_grid);
            Controls.Add(bottom);
            Controls.Add(top);

            if (!fromCfip)
            {
                var menu = new ContextMenuStrip();
                menu.Items.Add("显示主界面", null, delegate { ShowFromTray(); });
                menu.Items.Add("检测", null, delegate { ShowFromTray(); if (!_busy) RunUpdate(); });
                menu.Items.Add("打开 hosts", null, delegate
                {
                    try { System.Diagnostics.Process.Start("notepad.exe", HostsManager.HostsPath); } catch { }
                });
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("退出", null, delegate { _reallyExit = true; Close(); });
                _tray.Icon = AppIcon.Load();
                _tray.Text = "GitHub Hosts 直连";
                _tray.ContextMenuStrip = menu;
                _tray.DoubleClick += delegate { ShowFromTray(); };
                _tray.Visible = true;
            }

            Load += delegate
            {
                RefreshList();
                _ghMin = _cfg.Int("githubHostsRefreshMinutes", 5);
                if (_cfg.Bool("githubAutoUpdate", true) && _ghMin > 0)
                {
                    _nextRun = DateTime.Now.AddMinutes(Math.Max(1, _ghMin));
                    _timer.Interval = Math.Max(1, _ghMin) * 60000;
                    _timer.Tick += delegate
                    {
                        _nextRun = DateTime.Now.AddMinutes(Math.Max(1, _ghMin));
                        UpdateNextLabel();
                        if (!_busy) RunUpdate();
                        else _log.Write("[gh] 定时到点但正在检测，跳过本次");
                    };
                    _timer.Start();
                }
                _tick.Interval = 1000;
                _tick.Tick += delegate { UpdateNextLabel(); };
                _tick.Start();
                UpdateNextLabel();
            };
        }

        private void UpdateNextLabel()
        {
            if (_ghMin <= 0 || !_cfg.Bool("githubAutoUpdate", true))
            {
                _lblNext.Text = "下次运行: 已关闭";
                return;
            }
            var left = _nextRun - DateTime.Now;
            if (left.TotalSeconds <= 0) { _lblNext.Text = "下次运行: 即将执行"; return; }
            _lblNext.Text = "下次运行: " + _nextRun.ToString("HH:mm:ss") +
                            "（还有 " + (int)left.TotalMinutes + " 分 " + left.Seconds + " 秒）";
        }

        private void SetState(string text, Color color)
        {
            _lblState.Text = "状态: " + text;
            _lblState.ForeColor = color;
        }

        // ---------- 托盘 ----------

        private void ShowFromTray()
        {
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_fromCfip && !_reallyExit)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            _tray.Visible = false;
            base.OnFormClosing(e);
        }

        // ---------- 缓存 ----------

        private static string CachePath()
        {
            try { return Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "gh-pool-cache.ini"); }
            catch { return "gh-pool-cache.ini"; }
        }

        private List<string[]> SnapshotRows()
        {
            var rows = new List<string[]>();
            foreach (DataGridViewRow r in _grid.Rows)
            {
                var seq = Convert.ToString(r.Cells[0].Value);
                var dom = Convert.ToString(r.Cells[1].Value);
                var ip = Convert.ToString(r.Cells[2].Value);
                var lat = Convert.ToString(r.Cells[3].Value);
                var st = Convert.ToString(r.Cells[4].Value);
                if (string.IsNullOrEmpty(ip) || string.IsNullOrEmpty(dom)) continue;
                rows.Add(new[] { ip, dom, lat, st, seq });
            }
            return rows;
        }

        private List<string[]> LoadCache()
        {
            var rows = new List<string[]>();
            try
            {
                if (!File.Exists(CachePath())) return rows;
                foreach (var line in File.ReadAllLines(CachePath()))
                {
                    if (line.Length == 0) continue;
                    var p = line.Split('\t');
                    if (p.Length < 2) continue;
                    rows.Add(new[] { p[0], p[1], p.Length > 2 ? p[2] : "", p.Length > 3 ? p[3] : "", "" });
                }
            }
            catch (Exception ex) { _log.Write("[warn] 缓存读取失败: " + ex.Message); }
            return rows;
        }

        private void SaveCache(List<string[]> rows)
        {
            try
            {
                var sb = new StringBuilder();
                foreach (var r in rows)
                    sb.Append(r[0]).Append('\t').Append(r[1]).Append('\t').Append(r.Length > 2 ? r[2] : "").Append('\n');
                File.WriteAllText(CachePath(), sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception ex) { _log.Write("[warn] 缓存写入失败: " + ex.Message); }
        }

        // ---------- 渲染 ----------

        private void FillRows(List<string[]> rows)
        {
            var active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in HostsManager.ReadGhLines())
            {
                int sp = line.IndexOf(' ');
                if (sp > 0) active.Add(line.Substring(0, sp) + "|" + line.Substring(sp + 1).Trim());
            }

            var counter = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var domOrder = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            int domCount = 0;

            // 按域名首次出现的顺序分组（OrderBy 是稳定排序），保证序号天然从 1.1 递增
            var firstSeen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            int seq = 0;
            foreach (var r in rows) if (!firstSeen.ContainsKey(r[1])) firstSeen[r[1]] = seq++;
            var ordered = rows.OrderBy(r => firstSeen[r[1]]).ToList();

            _grid.SuspendLayout();
            _grid.Rows.Clear();
            foreach (var r in ordered)
            {
                string ip = r[0], dom = r[1];
                string lat = r.Length > 2 ? r[2] : "";
                if (lat.Length == 0) lat = "…";
                bool detecting = _detecting;
                if (detecting) lat = "检测中";

                int di;
                if (!domOrder.TryGetValue(dom, out di)) { domCount += 1; di = domCount; domOrder[dom] = di; }
                int n;
                counter.TryGetValue(dom, out n);
                n += 1;
                counter[dom] = n;

                bool valid = active.Contains(ip + "|" + dom);
                int idx = _grid.Rows.Add(di + "." + n, dom, ip, lat, valid ? "有效" : "");
                if (detecting) _grid.Rows[idx].Cells[3].Style.ForeColor = Color.FromArgb(230, 126, 34);
                if (valid) _grid.Rows[idx].Cells[4].Style.ForeColor = Color.FromArgb(20, 130, 60);
            }
            _grid.ResumeLayout();

            _lblStatus.Text = "共 " + _grid.Rows.Count + " 条，" + domOrder.Count +
                              " 个域名（含 hosts 已写入的标「有效」）";
        }

        private void RefreshList()
        {
            // 先同步渲染缓存 + hosts 现有行，启动即有内容
            var seed = new List<string[]>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in LoadCache())
            {
                if (r[0].Length == 0 || r[1].Length == 0) continue;
                if (seen.Add(r[0] + "|" + r[1])) seed.Add(r);
            }
            foreach (var line in HostsManager.ReadGhLines())
            {
                int sp = line.IndexOf(' ');
                if (sp <= 0) continue;
                var ip = line.Substring(0, sp);
                var dom = line.Substring(sp + 1).Trim();
                if (seen.Add(ip + "|" + dom)) seed.Add(new[] { ip, dom, "", "", "" });
            }
            FillRows(seed);
            SaveCache(SnapshotRows());
            MeasureLatency();

            // 再后台补全候选池
            int pool = Math.Max(1, _cfg.Int("githubHostsPool", 12));
            Task.Factory.StartNew(delegate
            {
                List<KeyValuePair<string, string>> rows;
                try { rows = GitHubHosts.BuildPool(_cfg, _log, pool); }
                catch (Exception ex) { _log.Write("[warn] 候选池读取异常: " + ex.Message); rows = new List<KeyValuePair<string, string>>(); }
                if (IsDisposed || rows.Count == 0) return;
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        var merged = SnapshotRows();
                        var have = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var r in merged) have.Add(r[0] + "|" + r[1]);
                        var added = new List<string[]>();
                        foreach (var kv in rows)
                        {
                            if (!have.Add(kv.Value + "|" + kv.Key)) continue;
                            var nr = new[] { kv.Value, kv.Key, "", "", "" };
                            merged.Add(nr);
                            added.Add(nr);
                        }
                        FillRows(merged);
                        SaveCache(SnapshotRows());
                        if (added.Count > 0) MeasureLatency(added);
                        else _log.Write("[gh] 候选池无新增 IP，跳过重复检测");
                    }));
                }
                catch { }
            });
        }

        private void GridCellDoubleClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex != 1) return;
            var dom = Convert.ToString(_grid.Rows[e.RowIndex].Cells[1].Value);
            if (string.IsNullOrEmpty(dom)) return;
            DetectDomain(dom);
        }

        private void DetectDomain(string dom)
        {
            if (_busy || _measureCount > 0) { _log.Write("[gh] 正在检测中，忽略本次重测：" + dom); return; }
            var only = new List<string[]>();
            foreach (DataGridViewRow r in _grid.Rows)
                if (string.Equals(Convert.ToString(r.Cells[1].Value), dom, StringComparison.OrdinalIgnoreCase))
                    only.Add(new[] { Convert.ToString(r.Cells[2].Value), dom });
            if (only.Count == 0) return;
            _log.Write("[gh] 重测域名组：" + dom + "（" + only.Count + " 条）");
            MeasureLatency(only);
        }

        private void MeasureLatency()
        {
            MeasureLatency(null);
        }

        /// <summary>传 only 时只测这些 {ip,dom} 行（BuildPool 新加入的候选），否则全表。</summary>
        private void MeasureLatency(List<string[]> only)
        {
            var filter = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (only != null) foreach (var o in only) if (o.Length >= 2) filter.Add(o[0] + "|" + o[1]);

            var targets = new List<string[]>();
            var markRows = new List<int>();
            foreach (DataGridViewRow r in _grid.Rows)
            {
                var ip = Convert.ToString(r.Cells[2].Value);
                var dom = Convert.ToString(r.Cells[1].Value);
                if (filter.Count > 0 && !filter.Contains(ip + "|" + dom)) continue;
                targets.Add(new[] { r.Index.ToString(), dom, ip });
                markRows.Add(r.Index);
            }
            if (targets.Count == 0) return;
            if (filter.Count == 0) MarkAllDetecting();
            else
            {
                foreach (var i in markRows)
                {
                    if (i < 0 || i >= _grid.Rows.Count) continue;
                    _grid.Rows[i].Cells[3].Style.ForeColor = Color.FromArgb(230, 126, 34);
                    _grid.Rows[i].Cells[3].Value = "检测中";
                }
            }
            _detecting = filter.Count == 0;
            if (filter.Count == 0) SetState("正在检测延迟…", SystemColors.ControlText);
            _measureCount += 1;
            _btnUpdate.Enabled = false;

            int conc = Math.Max(1, Math.Min(32, _cfg.Int("githubProbeParallel", 8)));
            Task.Factory.StartNew(delegate
            {
                var res = new List<string[]>();
                try
                {
                    Parallel.ForEach(targets, new ParallelOptions { MaxDegreeOfParallelism = conc }, delegate(string[] row)
                    {
                        var p = GitHubHosts.Probe(_cfg, row[1], row[2]);
                        int ms = p.Ok ? (int)(p.TlsMs + p.TtfbMs) : -1;
                        string text = p.Ok ? ms + " ms" : "失败";
                        lock (res) { res.Add(new[] { row[0], text, row[1], row[2], ms.ToString() }); }
                    });
                }
                catch (Exception ex) { _log.Write("[warn] 延迟检测异常: " + ex.Message); }

                // 某个域名整组都没有可用 IP 时，这组再测一次
                try
                {
                    var okDoms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var rr in res) if (rr[4] != "-1") okDoms.Add(rr[2]);
                    var retryRows = new List<string[]>();
                    foreach (var t in targets) if (!okDoms.Contains(t[1])) retryRows.Add(t);
                    if (retryRows.Count > 0)
                    {
                        Thread.Sleep(600);
                        _log.Write("[retry] " + retryRows.Count + " 个候选所属域名无可用 IP，重测一次");
                        Parallel.ForEach(retryRows, new ParallelOptions { MaxDegreeOfParallelism = conc }, delegate(string[] row)
                        {
                            var p2 = GitHubHosts.Probe(_cfg, row[1], row[2]);
                            int ms2 = p2.Ok ? (int)(p2.TlsMs + p2.TtfbMs) : -1;
                            string text2 = p2.Ok ? ms2 + " ms" : "失败";
                            lock (res)
                            {
                                for (int i = res.Count - 1; i >= 0; i--) if (res[i][0] == row[0]) res.RemoveAt(i);
                                res.Add(new[] { row[0], text2, row[1], row[2], ms2.ToString() });
                            }
                        });
                    }
                }
                catch (Exception rex) { _log.Write("[warn] 整组重测异常: " + rex.Message); }
                if (IsDisposed) return;
                if (res.Count == 0)
                {
                    try { BeginInvoke(new Action(delegate { _measureCount = Math.Max(0, _measureCount - 1); if (_measureCount == 0) { _detecting = false; _btnUpdate.Enabled = !_busy; } })); } catch { }
                    return;
                }
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        ApplyResults(res);
                        SaveCache(SnapshotRows());
                        ApplyBestByLatency(res);
                        _lastMeasureEnd = DateTime.Now;
                        if (filter.Count == 0) SetState("就绪（共 " + _grid.Rows.Count + " 条）", Color.FromArgb(20, 130, 60));
                        _measureCount = Math.Max(0, _measureCount - 1);
                        if (_measureCount == 0) { _detecting = false; _btnUpdate.Enabled = !_busy; }
                    }));
                }
                catch { }
            });
        }

        /// <summary>开始检测时把全表延迟列标为「检测中」（橙色）。</summary>
        private void MarkAllDetecting()
        {
            foreach (DataGridViewRow r in _grid.Rows)
            {
                r.Cells[3].Style.ForeColor = Color.FromArgb(230, 126, 34);
                r.Cells[3].Value = "检测中";
            }
        }

        /// <summary>全部检测结束后一次性回填结果（行内 IP 未变才写入）。</summary>
        private void ApplyResults(List<string[]> res)
        {
            foreach (var item in res)
            {
                int idx;
                if (!int.TryParse(item[0], out idx)) continue;
                if (idx < 0 || idx >= _grid.Rows.Count) continue;
                var r = _grid.Rows[idx];
                if (Convert.ToString(r.Cells[2].Value) != item[3]) continue;
                r.Cells[3].Style.ForeColor = SystemColors.ControlText;
                r.Cells[3].Value = item[1];
            }
        }

        /// <summary>按本轮实测延迟重排 hosts：每域名取延迟最低且测通的 IP 优先，其余保留原有条目。</summary>
        private void ApplyBestByLatency(List<string[]> measured)
        {
            try
            {
                var lines = HostsManager.ReadGhLines();

                var domains = new List<string>();
                var byDom = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                foreach (var line in lines)
                {
                    int sp = line.IndexOf(' ');
                    if (sp <= 0) continue;
                    string ip = line.Substring(0, sp);
                    string d = line.Substring(sp + 1).Trim();
                    if (d.Length == 0) continue;
                    List<string> list;
                    if (!byDom.TryGetValue(d, out list)) { list = new List<string>(); byDom[d] = list; domains.Add(d); }
                    if (!list.Contains(ip)) list.Add(ip);
                }

                foreach (var m in measured)
                {
                    if (m.Length < 5) continue;
                    var dm = m[2];
                    if (string.IsNullOrEmpty(dm) || byDom.ContainsKey(dm)) continue;
                    byDom[dm] = new List<string>();
                    domains.Add(dm);
                }

                int keep = Math.Max(1, _cfg.Int("githubHostsIps", 3));
                var outLines = new List<string>();
                bool changed = false;
                int okCount = 0;

                foreach (var d in domains)
                {
                    var cur = byDom[d];
                    var cands = new List<KeyValuePair<string, int>>();
                    foreach (var m in measured)
                    {
                        if (m.Length < 5) continue;
                        if (!string.Equals(m[2], d, StringComparison.OrdinalIgnoreCase)) continue;
                        int ms;
                        if (!int.TryParse(m[4], out ms) || ms < 0) continue;
                        okCount += 1;
                        cands.Add(new KeyValuePair<string, int>(m[3], ms));
                    }
                    cands.Sort(delegate(KeyValuePair<string, int> a, KeyValuePair<string, int> b) { return a.Value.CompareTo(b.Value); });

                    bool measuredThisRound = false;
                    foreach (var m in measured)
                        if (m.Length >= 5 && string.Equals(m[2], d, StringComparison.OrdinalIgnoreCase)) { measuredThisRound = true; break; }

                    var next = new List<string>();
                    if (!measuredThisRound)
                    {
                        next = cur;
                    }
                    else
                    {
                        foreach (var kv in cands)
                            if (!next.Contains(kv.Key) && next.Count < keep) next.Add(kv.Key);
                        if (next.Count == 0)
                        {
                            int st;
                            _failStreak.TryGetValue(d, out st);
                            DateTime lastFail;
                            if (!_lastFailAt.TryGetValue(d, out lastFail)) lastFail = DateTime.MinValue;
                            if ((DateTime.Now - lastFail).TotalMinutes >= 2) { st += 1; _lastFailAt[d] = DateTime.Now; }
                            _failStreak[d] = st;
                            if (st < 2)
                            {
                                next = cur;
                                _log.Write("[gh] " + d + " 本轮无可用 IP，暂保留（连续失败 " + st + " 轮）");
                            }
                            else _log.Write("[gh] " + d + " 连续 " + st + " 轮无可用 IP，从 hosts 剔除");
                        }
                        else _failStreak[d] = 0;
                    }
                    if (!next.SequenceEqual(cur, StringComparer.OrdinalIgnoreCase)) changed = true;
                    foreach (var ip in next) outLines.Add(ip + " " + d);
                }

                if (okCount == 0)
                {
                    _log.Write("[gh] 按延迟排序：本轮全部探测失败，hosts 保持不变");
                    return;
                }
                if (outLines.Count == 0)
                {
                    _log.Write("[gh] 全部域名无可用 IP，hosts 保持不变");
                    return;
                }
                if (!changed)
                {
                    _log.Write("[gh] 按延迟排序：hosts 顺序已是最优，无需变更");
                    return;
                }
                var r = HostsManager.ApplyGh(_cfg, outLines, _log);
                _log.Write("[gh] 按延迟更新 hosts：" + (r.Ok ? (r.Changed ? "已写入" : "无变化") : "失败 " + r.Message));
                if (r.Ok) RefreshStatusColumn(outLines);
            }
            catch (Exception ex) { _log.Write("[warn] 按延迟更新 hosts 异常: " + ex.Message); }
        }

        /// <summary>按最新的 hosts 内容重画状态列（只有已写入的才标绿色「有效」）。</summary>
        private void RefreshStatusColumn(List<string> lines)
        {
            try
            {
                var active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var l in lines)
                {
                    int sp = l.IndexOf(' ');
                    if (sp <= 0) continue;
                    active.Add(l.Substring(0, sp) + "|" + l.Substring(sp + 1).Trim());
                }
                foreach (DataGridViewRow row in _grid.Rows)
                {
                    string key = Convert.ToString(row.Cells[2].Value) + "|" + Convert.ToString(row.Cells[1].Value);
                    bool valid = active.Contains(key);
                    row.Cells[4].Value = valid ? "有效" : "";
                    row.Cells[4].Style.ForeColor = valid ? Color.FromArgb(20, 130, 60) : SystemColors.ControlText;
                }
            }
            catch { }
        }

        /// <summary>把所有行的延迟列置为「检测中」，等待实测结果回填。</summary>
        /// <summary>只更新某一行（按 IP 校验，避免列表刷新后改错行）的延迟列。</summary>
        private void SetLatency(int idx, string ip, string text, bool detecting)
        {
            if (idx < 0 || idx >= _grid.Rows.Count) return;
            if (Convert.ToString(_grid.Rows[idx].Cells[2].Value) != ip) return;
            _grid.Rows[idx].Cells[3].Value = text;
            _grid.Rows[idx].Cells[3].Style.ForeColor = detecting ? Color.FromArgb(230, 126, 34) : SystemColors.ControlText;
        }

        private void BtnUpdateClick(object sender, EventArgs e) { RunUpdate(); }

        private void RunUpdate()
        {
            if (_busy) return;
            _busy = true;
            _btnUpdate.Enabled = false;
            _detecting = true;
            MarkAllDetecting();
            SetState("检测中…", SystemColors.ControlText);
            _lblStatus.Text = "检测中…";
            Task.Factory.StartNew(delegate
            {
                GitHubHosts.GhResult r;
                try { r = GitHubHosts.Run(_cfg, _log); }
                catch (Exception ex) { r = new GitHubHosts.GhResult { Ok = false, Error = ex.Message }; }
                if (IsDisposed) return;
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        _busy = false;
                        _btnUpdate.Enabled = true;
                        _detecting = false;
                        RefreshList();
                        _lblStatus.Text = r.Ok
                            ? "可用 " + r.Map.Count + "/" + r.Domains + " 个域名" + (r.HostsChanged ? "（已写入 hosts）" : "（无变化）")
                            : "检测失败: " + r.Error;
                        SetState(r.Ok
                            ? "就绪（可用 " + r.Map.Count + "/" + r.Domains + " 个域名）"
                            : "失败: " + r.Error,
                            r.Ok ? Color.FromArgb(20, 130, 60) : Color.FromArgb(192, 57, 43));
                    }));
                }
                catch { }
            });
        }

        private void BtnStartupClick(object sender, EventArgs e)
        {
            try
            {
                StartupManager.Set(StartupValueName, _chkStartup.Checked);
                _chkStartup.Checked = StartupManager.IsEnabled(StartupValueName);
                _log.Write("[startup] 开机启动" + (_chkStartup.Checked ? "已开启" : "已关闭"));
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "开机启动", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _chkStartup.Checked = StartupManager.IsEnabled(StartupValueName);
            }
        }
    }
}
