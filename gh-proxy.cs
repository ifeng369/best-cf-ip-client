// GitHub 代理工具（gh-proxy）：把 GitHub 全域名经 hosts 指向 127.0.0.1，
// 由本程序在 127.0.0.1:443 上做 TLS 终结并转发到 Cloudflare Worker（gh.ifeng369.top）。
// 可独立运行，也可被 cfip-client.exe 用 --from-cfip 拉起。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CfipClient
{
    internal static class GhProxyProgram
    {
        [STAThread]
        private static int Main(string[] args)
        {
            bool fromCfip = args != null && Array.IndexOf(args, "--from-cfip") >= 0;
            var dir = Path.GetDirectoryName(Application.ExecutablePath);
            var cfgPath = Path.Combine(dir, "config.ini");
            var cfg = File.Exists(cfgPath) ? Config.Load(cfgPath) : Config.CreateDefault(cfgPath);
            var logDir = Path.Combine(dir, "logs");
            Logger.Prune(logDir, cfg.Int("logKeepDays", 14));
            var log = new Logger(Path.Combine(logDir, "gh-proxy-" + DateTime.Now.ToString("yyyyMMdd") + ".log"));
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new GhProxyForm(cfg, log, fromCfip));
            return 0;
        }
    }

    internal class GhProxyForm : Form
    {
        private const string StartupValueName = "gh-proxy";

        private readonly Config _cfg;
        private readonly Logger _log;
        private readonly bool _fromCfip;

        private readonly Label _lblState = new Label();
        private readonly Label _lblUpstream = new Label();
        private readonly TextBox _logBox = new TextBox();
        private readonly Button _btnToggle = new Button();
        private readonly Button _btnSettings = new Button();
        private readonly Button _btnHosts = new Button();
        private readonly CheckBox _chkStartup = new CheckBox();
        private readonly Label _lblSpeed = new Label();
        private readonly Label _lblConn = new Label();
        private readonly Label _lblTotal = new Label();
        private readonly NotifyIcon _tray = new NotifyIcon();
        private readonly System.Windows.Forms.Timer _tick = new System.Windows.Forms.Timer();

        private long _lastBytes;
        private DateTime _lastAt = DateTime.Now;
        private bool _busy;
        private bool _reallyExit;

        public GhProxyForm(Config cfg, Logger log, bool fromCfip)
        {
            _cfg = cfg;
            _log = log;
            _fromCfip = fromCfip;

            Text = "GitHub 代理";
            ClientSize = new Size(900, 560);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96F, 96F);
            Icon = AppIcon.Load();

            var top = new Panel { Dock = DockStyle.Top, Height = 62, Padding = new Padding(12, 8, 12, 4) };
            _lblState.AutoSize = true;
            _lblState.Location = new Point(12, 10);
            _lblState.Font = new Font(Font.FontFamily, Font.Size, FontStyle.Bold);
            _lblUpstream.AutoSize = true;
            _lblUpstream.Location = new Point(12, 36);
            _lblUpstream.ForeColor = SystemColors.GrayText;
            top.Controls.Add(_lblState);
            top.Controls.Add(_lblUpstream);

            _logBox.Multiline = true;
            _logBox.ReadOnly = true;
            _logBox.ScrollBars = ScrollBars.Vertical;
            _logBox.WordWrap = true;
            _logBox.Dock = DockStyle.Fill;
            _logBox.BackColor = Color.White;
            _logBox.Font = new Font("Consolas", 9F);

            var bottom = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 52,
                Padding = new Padding(10, 8, 10, 4)
            };

            var left = new FlowLayoutPanel
            {
                Dock = DockStyle.Left,
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false
            };

            _btnToggle.Text = "启动代理";
            _btnToggle.Size = new Size(96, 32);
            _btnToggle.Margin = new Padding(0, 0, 8, 0);
            _btnToggle.Click += BtnToggleClick;

            _btnHosts.Text = "打开 hosts";
            _btnHosts.Size = new Size(96, 32);
            _btnHosts.Margin = new Padding(0, 0, 8, 0);
            _btnHosts.Click += delegate
            {
                try { System.Diagnostics.Process.Start("notepad.exe", HostsManager.HostsPath); } catch { }
            };

            _btnSettings.Text = "设置";
            _btnSettings.Size = new Size(72, 32);
            _btnSettings.Margin = new Padding(0, 0, 8, 0);
            _btnSettings.Click += delegate { OpenSettings(); };

            _chkStartup.Text = "开机启动";
            _chkStartup.AutoSize = true;
            _chkStartup.Margin = new Padding(4, 9, 0, 0);
            _chkStartup.Checked = StartupManager.IsEnabled(StartupValueName);
            _chkStartup.Visible = !fromCfip;
            _chkStartup.Click += BtnStartupClick;

            // 右下角三组指标：各自固定左边起点，数值变长向右扩张，不带动标签位移
            _lblSpeed.AutoSize = true;
            _lblSpeed.Font = new Font("Consolas", 9F);
            _lblSpeed.Location = new Point(470, 18);
            _lblSpeed.Text = "速度 0 B/s";
            _lblConn.AutoSize = true;
            _lblConn.Font = new Font("Consolas", 9F);
            _lblConn.Location = new Point(620, 18);
            _lblConn.Text = "连接 0";
            _lblTotal.AutoSize = true;
            _lblTotal.Font = new Font("Consolas", 9F);
            _lblTotal.Location = new Point(730, 18);
            _lblTotal.Text = "累计 0 B";

            left.Controls.Add(_btnToggle);
            left.Controls.Add(_btnSettings);
            left.Controls.Add(_btnHosts);
            left.Controls.Add(_chkStartup);

            bottom.Controls.Add(left);
            bottom.Controls.Add(_lblSpeed);
            bottom.Controls.Add(_lblConn);
            bottom.Controls.Add(_lblTotal);

            Controls.Add(_logBox);
            Controls.Add(bottom);
            Controls.Add(top);

            if (!fromCfip)
            {
                var menu = new ContextMenuStrip();
                menu.Items.Add("显示主界面", null, delegate { ShowFromTray(); });
                menu.Items.Add("启动代理", null, delegate { ShowFromTray(); StartProxy(); });
                menu.Items.Add("停止代理", null, delegate { StopProxy(); });
                menu.Items.Add("打开 hosts", null, delegate
                {
                    try { System.Diagnostics.Process.Start("notepad.exe", HostsManager.HostsPath); } catch { }
                });
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("退出", null, delegate { _reallyExit = true; Close(); });
                _tray.Icon = AppIcon.Load();
                _tray.Text = "GitHub 代理";
                _tray.ContextMenuStrip = menu;
                _tray.DoubleClick += delegate { ShowFromTray(); };
                _tray.Visible = true;
            }

            _tick.Interval = 1000;
            _tick.Tick += delegate { DrainLog(); };
            _tick.Start();

            Load += delegate
            {
                CenterToScreen();
                RefreshState();
                DrainLog();
                if (_cfg.Bool("githubWebProxy", false)) StartProxy();
            };
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_fromCfip && !_reallyExit)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            try { GitHubWebProxy.Stop(_cfg, _log); } catch { }
            _tray.Visible = false;
            base.OnFormClosing(e);
        }

        private void ShowFromTray()
        {
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
        }

        private void RefreshState()
        {
            bool on = GitHubWebProxy.IsRunning;
            _btnToggle.Text = on ? "停止代理" : "启动代理";
            _lblState.Text = on ? "状态: 运行中" : "状态: 已停止";
            _lblState.ForeColor = on ? Color.FromArgb(20, 130, 60) : Color.FromArgb(192, 57, 43);
            _lblUpstream.Text = "监听 127.0.0.1:" + _cfg.Int("githubWebProxyPort", 443) +
                                "  ·  PAC 127.0.0.1:" + GitHubWebProxy.PacPort(_cfg) +
                                "  ·  模式 " + GitHubWebProxy.Mode(_cfg) +
                                "  ·  已选域名 " + GitHubWebProxy.ActiveDomains(_cfg).Count + " 个" +
                                "  →  " + _cfg.Str("githubWebProxyUpstream", "https://gh.ifeng369.top");
        }

        private void StartProxy()
        {
            if (_busy || GitHubWebProxy.IsRunning) { RefreshState(); return; }
            _busy = true;
            _btnToggle.Enabled = false;
            _lblState.Text = "状态: 正在启动…";
            _lblState.ForeColor = SystemColors.ControlText;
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
                        _busy = false;
                        _btnToggle.Enabled = true;
                        if (!ok)
                        {
                            _log.Write("[gh-proxy] 启动失败" + (err == null ? "" : ": " + err));
                            _lblState.Text = "状态: 启动失败" + (err == null ? "" : "（" + err + "）");
                            _lblState.ForeColor = Color.FromArgb(192, 57, 43);
                        }
                        RefreshState();
                    }));
                }
                catch { }
            });
        }

        private void StopProxy()
        {
            if (_busy) return;
            try { GitHubWebProxy.Stop(_cfg, _log); }
            catch (Exception ex) { _log.Write("[gh-proxy] 停止失败: " + ex.Message); }
            RefreshState();
        }

        private void BtnToggleClick(object sender, EventArgs e)
        {
            if (GitHubWebProxy.IsRunning) StopProxy(); else StartProxy();
        }

        private void OpenSettings()
        {
            using (var dlg = new ProxySettingsForm(_cfg, _log))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                _log.Write("[设置] 模式 " + dlg.Mode + "，勾选域名 " + dlg.SelectedCount + " 个，系统代理 " + (dlg.UseSystemProxy ? "开" : "关"));
                if (GitHubWebProxy.IsRunning) StopProxy();
                RefreshState();
                StartProxy();
            }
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
                MessageBox.Show(this, ex.Message, "设置失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _chkStartup.Checked = StartupManager.IsEnabled(StartupValueName);
            }
        }

        private void DrainLog()
        {
            try
            {
                var lines = GitHubWebProxy.DrainLog(300);
                if (lines.Length > 0)
                {
                    var sb = new StringBuilder();
                    foreach (var ln in lines)
                    {
                        string rest = ln;
                        while (rest.Length > 110)
                        {
                            int cut = rest.LastIndexOf('/', 110);
                            if (cut < 40) cut = 110;
                            sb.AppendLine(rest.Substring(0, cut + 1));
                            rest = rest.Substring(cut + 1);
                        }
                        sb.AppendLine(rest);
                    }
                    _logBox.AppendText(sb.ToString());
                    if (_logBox.TextLength > 200000)
                        _logBox.Text = _logBox.Text.Substring(_logBox.TextLength - 160000);
                    _logBox.SelectionStart = _logBox.TextLength;
                    _logBox.ScrollToCaret();
                }
                long total = GitHubWebProxy.TotalBytes;
                double secs = (DateTime.Now - _lastAt).TotalSeconds;
                if (secs >= 0.9)
                {
                    double bps = (total - _lastBytes) / secs;
                    _lastBytes = total;
                    _lastAt = DateTime.Now;
                    _lblSpeed.Text = "速度 " + FormatSize((long)bps) + "/s";
                    _lblConn.Text = "连接 " + GitHubWebProxy.Active;
                    _lblTotal.Text = "累计 " + FormatSize(total);
                }
                if (GitHubWebProxy.IsRunning != (string.CompareOrdinal(_btnToggle.Text, "停止代理") == 0))
                    RefreshState();
            }
            catch { }
        }

        private static string FormatSize(long bytes)
        {
            if (bytes >= 1073741824L) return (bytes / 1073741824.0).ToString("0.00") + " GB";
            if (bytes >= 1048576L) return (bytes / 1048576.0).ToString("0.00") + " MB";
            if (bytes >= 1024L) return (bytes / 1024.0).ToString("0.0") + " KB";
            return bytes + " B";
        }
    }

    /// <summary>代理设置：勾选哪些域名走代理，以及工作模式（PAC / hosts）。</summary>
    internal class ProxySettingsForm : Form
    {
        private readonly Config _cfg;
        private readonly CheckedListBox _list = new CheckedListBox();
        private readonly ComboBox _mode = new ComboBox();
        private readonly CheckBox _chkSystem = new CheckBox();
        private readonly Label _lblPac = new Label();
        private static readonly string[] ModeKeys = { "pac", "hosts", "both" };

        public string Mode { get; private set; }
        public bool UseSystemProxy { get { return _chkSystem.Checked; } }

        public int SelectedCount
        {
            get
            {
                int n = 0;
                foreach (var o in _list.CheckedItems) n++;
                return n;
            }
        }

        public ProxySettingsForm(Config cfg, Logger log)
        {
            _cfg = cfg;
            Text = "代理设置";
            ClientSize = new Size(452, 496);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96F, 96F);
            try { Icon = AppIcon.Load(); } catch { }

            var lbl = new Label();
            lbl.Text = "勾选的域名走代理（经 gh.ifeng369.top），不勾选的走直连：";
            lbl.AutoSize = true;
            lbl.Location = new Point(14, 12);
            Controls.Add(lbl);

            var active = GitHubWebProxy.ActiveDomains(cfg);
            foreach (var d in GitHubWebProxy.Known)
            {
                bool on = active.Contains(d.ToLowerInvariant());
                _list.Items.Add(d, on);
            }
            _list.Location = new Point(14, 38);
            _list.Size = new Size(424, 250);
            _list.CheckOnClick = true;
            _list.Font = new Font("Consolas", 9F);
            Controls.Add(_list);

            var btnAll = new Button();
            btnAll.Text = "全选";
            btnAll.Size = new Size(72, 28);
            btnAll.Location = new Point(14, 296);
            btnAll.Click += delegate
            {
                for (int i = 0; i < _list.Items.Count; i++) _list.SetItemChecked(i, true);
            };
            Controls.Add(btnAll);

            var btnNone = new Button();
            btnNone.Text = "全不选";
            btnNone.Size = new Size(72, 28);
            btnNone.Location = new Point(94, 296);
            btnNone.Click += delegate
            {
                for (int i = 0; i < _list.Items.Count; i++) _list.SetItemChecked(i, false);
            };
            Controls.Add(btnNone);

            var lblMode = new Label();
            lblMode.Text = "模式";
            lblMode.AutoSize = true;
            lblMode.Location = new Point(14, 340);
            Controls.Add(lblMode);

            _mode.DropDownStyle = ComboBoxStyle.DropDownList;
            _mode.Items.Add("pac（不改 hosts，走系统代理/PAC）");
            _mode.Items.Add("hosts（把域名指向 127.0.0.1）");
            _mode.Items.Add("both（两者都用）");
            _mode.Location = new Point(66, 336);
            _mode.Size = new Size(372, 24);
            var cur = Array.IndexOf(ModeKeys, GitHubWebProxy.Mode(cfg));
            _mode.SelectedIndex = cur < 0 ? 0 : cur;
            Controls.Add(_mode);

            _chkSystem.Text = "同时设置 Windows 系统代理（浏览器走 PAC）";
            _chkSystem.AutoSize = true;
            _chkSystem.Location = new Point(14, 366);
            _chkSystem.Checked = cfg.Bool("githubWebProxySystemProxy", true);
            Controls.Add(_chkSystem);

            _lblPac.AutoSize = true;
            _lblPac.ForeColor = SystemColors.GrayText;
            _lblPac.Location = new Point(14, 392);
            _lblPac.Text = "PAC 地址: " + GitHubWebProxy.PacUrl(cfg);
            Controls.Add(_lblPac);

            var ok = new Button();
            ok.Text = "确定";
            ok.Size = new Size(80, 30);
            ok.Location = new Point(268, 430);
            ok.Click += delegate
            {
                var picked = new List<string>();
                foreach (var o in _list.CheckedItems) picked.Add(o.ToString());
                _cfg.Set("githubProxyDomains", string.Join("|", picked.ToArray()));
                Mode = ModeKeys[Math.Max(0, _mode.SelectedIndex)];
                _cfg.Set("githubWebProxyMode", Mode);
                _cfg.Set("githubWebProxySystemProxy", _chkSystem.Checked ? "true" : "false");
                try { _cfg.Save(); } catch (Exception ex) { try { log.Write("[设置] 保存失败: " + ex.Message); } catch { } }
                DialogResult = DialogResult.OK;
                Close();
            };
            Controls.Add(ok);

            var cancel = new Button();
            cancel.Text = "取消";
            cancel.Size = new Size(80, 30);
            cancel.Location = new Point(358, 430);
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(cancel);

            AcceptButton = ok;
            CancelButton = cancel;
        }
    }
}
