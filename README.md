# best-cf-ip client

Windows 桌面客户端（.NET Framework 4.x / WinForms / 单 exe）：每小时优选 Cloudflare IP，生成 `best-cf-ip.txt` 推送到 `ifeng369/best-cf-ip`，把最优 IP 写进 hosts 的 Cloudflare 块。

## 运行

```powershell
.\build.ps1

.\cfip-client.exe              # 主程序（常驻托盘）
.\cfip-client.exe --once       # 跑一轮：检测 + 发布 + hosts
.\cfip-client.exe --dry-run    # 只检测，不发布、不改 hosts
.\cfip-client.exe --no-hosts   # 不写 hosts
```

程序需要管理员权限（写 hosts），exe 内嵌 `requireAdministrator` 清单，登录自启会弹一次 UAC。

## 界面

底部按钮：`检测 | 配置 | 打开日志 | Hosts | ☐开机启动`

- `IP 列表`：双击一行把它写入 hosts；右键可选「设为 host IP」
- `检测`：配好 PAT 和发布仓库后，每轮检测完成会自动发布到 GitHub；未配置则只检测 IP，不同步数据
- `配置`：界面化改配置（仓库、PAT、数据源、探测域名、测速路径、并发、定时、hosts 开关）

## 文件

| 文件 | 说明 |
| --- | --- |
| `cfip-client.cs` | 全部源码（CF 优选、发布、hosts、配置界面、日志、托盘） |
| `build.ps1` | 调用系统自带 csc 编译 |
| `config.sample.ini` | 配置样例（`config.ini` 含 DPAPI 加密 token，不入库） |
| `state.ini` | 上次运行结果（启动后直接回显，不重跑） |
| `logs/` | 运行日志，保留 14 天 |

## Cloudflare IP 优选

- 抓取数据源列表，取第一个可用的候选列表
- 两轮探测：第一轮 TCP 握手 → TLS 握手（严格校验证书）→ `GET /cdn-cgi/trace`；第二轮多次采样复核
- 生成 `best-cf-ip.txt` 并提交到仓库（第二轮复测通过、按速度排序的 IP）；格式 `104.17.156.65:443#US-112409-0001 🇺🇸 SJC 1.2M`，倒数第二段是机房码（来自 `cdn-cgi/trace` 的 `colo=`），末段是下载速度（`1.2M` = MB/s，不足 1M 写 `850K`），没测到速度就不写；内容不变时跳过提交
- 把最优 IP 写进 hosts 的 `# >>> best-cf-ip client managed` 块，写前备份、改后刷新 DNS，IP 抖动时沿用仍可用且分数接近的旧 IP
- 列表新增「机房」列；排序时与当前最优 IP 同机房的候选享受 8% 的分数容差，减少机房之间的来回切换
- 每轮结束按原因统计失败分布写进日志；测速连续 N 个 429 判定被限速，直接中止本轮并改为按延迟排序

定时完全由程序内的计时器负责（不用计划任务）。启动不自动跑，之后每 `intervalMinutes` 分钟一轮；手动点按钮会重算下次时间。关窗口收进托盘；托盘菜单可显示界面、立即检测、打开日志目录、退出。

## 配置要点（config.ini）

| 键 | 默认 | 说明 |
| --- | --- | --- |
| `sourceUrls` | jsDelivr 列表源 | CF IP 列表源，`|` 分隔依次回退 |
| `probeHost` / `probePath` | speed.cloudflare.com / /cdn-cgi/trace | 探测目标 |
| `concurrency` / `round2Concurrency` | 16 / 8 | 两轮探测并发 |
| `minPass` | 15 | 最少通过数 |
| `probeSamples` | 3 | 第二轮每个 IP 采样次数 |
| `adaptiveConcurrency` | true | 并发自适应 |
| `speedTestEnabled` / `speedTestPath` | true / /__down?bytes=1048576 | 吞吐测速开关与下载样本路径 |
| `speedCapBytes` / `speedTop` / `speedConcurrency` | 524288 / 60 / 4 | 每个 IP 最多下载字节、测速 IP 个数、测速并发 |
| `speedBitsLimit` / `speedTimeLimitMs` | 4194304 / 6000 | 每个 IP 最多下载比特与耗时 |
| `speedLimitAbort` | 3 | 连续 N 个 429 中止本轮测速 |
| `speedTestAsync` | true | 测速在界面后台执行 |
| `intervalMinutes` | 60 | 定时检测间隔 |
| `runOnStart` | false | 启动是否立刻跑一轮 |
| `repoOwner` / `repoName` | ifeng369 / best-cf-ip | 发布目标仓库（文件固定 `best-cf-ip.txt`，见上） |
| `repoBranch` / `commitMessage` | main / chore: update best-cf-ip.txt [skip ci] | 发布分支与提交信息 |
| `tokenDpapi` | — | GitHub PAT，程序内 DPAPI 加密保存，请勿手填明文 |
| `hostsEnabled` | true | 是否写 Cloudflare hosts 块 |
| `hostsDomains` | 空 | 写入 Cloudflare 块的域名列表 |
| `logKeepDays` | 14 | 日志保留天数 |

## 说明

- 编译用系统自带 `csc.exe`（`C:\Windows\Microsoft.NET\Framework64\v4.0.30319`），零第三方依赖
- 源码为 C# 5 语法（csc 4.8 默认），不能用 `out var`、不能在 catch 中 await
- 推送更新：`git -c http.version=HTTP/1.1 -c http.sslBackend=schannel push`（默认 OpenSSL 后端在本机会握手失败）
