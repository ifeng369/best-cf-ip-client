# best-cf-ip client

Windows 桌面客户端（.NET Framework 4.x / WinForms / 单 exe）：

- `cfip-client.exe` —— 每小时优选 Cloudflare IP，生成 `best-cf-ip.txt` 推送到 `ifeng369/best-cf-ip`，把最优 IP 写进 hosts 的 Cloudflare 块；同时内置 GitHub 代理：在 `127.0.0.1:8080` 提供 CONNECT 代理（默认写入系统代理，不写 hosts），或把域名在 hosts 里指向 `127.0.0.1:443` 做 TLS 终结，统一转发到 Cloudflare Worker（`gh.ifeng369.top`）

## 运行

```powershell
.\build.ps1

.\cfip-client.exe              # 主程序（常驻托盘）
.\cfip-client.exe --once       # 跑一轮：检测 + 发布 + hosts + GitHub 代理（如有）
.\cfip-client.exe --dry-run    # 只检测，不发布、不改 hosts
.\cfip-client.exe --no-hosts   # 不写 hosts
```

程序需要管理员权限（写 hosts、装本地根证书），exe 内嵌 `requireAdministrator` 清单，登录自启会弹一次 UAC。

## 界面

底部按钮：`检测并发布 | 检测 | 配置 | 打开日志 | 打开 hosts | ☐开机启动 | ☐GitHub代理`

- `IP 列表`：双击一行把它写入 hosts；右键可选「设为 host IP」或「设为 GitHub 代理」（设为代理后会校验该 IP 能否访问 GitHub，失败时顶部 hosts 后面显示错误）
- `检测并发布`：只有配了 PAT 和发布仓库时才显示（否则自动隐藏）
- `配置`：界面化改配置（仓库、PAT、数据源、探测域名、并发、定时、hosts 开关），底部「代理设置…」打开域名勾选窗口
- `GitHub代理`：直接开关代理，勾上即启动 443/8080 监听

## 文件

| 文件 | 说明 |
| --- | --- |
| `cfip-client.cs` | 全部源码（CF 优选、发布、hosts、代理、配置界面、日志、托盘） |
| `build.ps1` | 调用系统自带 csc 编译 |
| `config.sample.ini` | 配置样例（`config.ini` 含 DPAPI 加密 token，不入库） |
| `state.ini` | 上次运行结果（启动后直接回显，不重跑） |
| `logs/` | 运行日志，保留 14 天 |
| `gh-proxy-ca.pfx` | 本地根证书（首次运行自动生成） |

## Cloudflare IP 优选

- 抓取多个源（jsDelivr → gh.ifeng369.top → raw 依次回退），取第一个可用的候选列表
- 两轮探测：第一轮 TCP 握手 → TLS 握手（严格校验证书）→ `GET /cdn-cgi/trace`；第二轮用 GitHub 真实响应校验（默认 `GET /https://api.github.com/rate_limit`，必须 200 且返回 rate_limit JSON），403/错误页的边缘 IP 直接剔除
- 生成两个文件并提交到仓库：`best-cf-ip.txt`（第一轮通过的全部 IP）与 `best-cf-ip-github.txt`（第二轮通过、GitHub 真响应校验过的 IP）；格式 `104.17.156.65:443#US-112409-0001 🇺🇸 SJC 1.2M`，倒数第二段是机房码（来自 `cdn-cgi/trace` 的 `colo=`），末段是下载速度（`1.2M` = MB/s，不足 1M 写 `850K`），没测到速度就不写；两文件都不变时跳过提交
- 把最优 IP 写进 hosts 的 `# >>> best-cf-ip client managed` 块，写前备份、改后刷新 DNS，IP 抖动时沿用仍可用且分数接近的旧 IP
- 列表新增「机房」列；排序时与当前最优 IP 同机房的候选享受 8% 的分数容差，减少机房之间的来回切换
- 每轮结束按原因统计失败分布（连接超时 / TLS / GitHub 403 / 5xx / 无 colo …）写进日志；测速连续 N 个 429 判定被限速，直接中止本轮并改为按延迟排序

定时完全由程序内的计时器负责（不用计划任务）。启动不自动跑，之后每 `intervalMinutes` 分钟一轮；手动点按钮会重算下次时间。关窗口收进托盘；托盘菜单可显示界面、立即检测、打开日志、退出。

## Cloudflare API Token 权限（部署向导用）

部署向导（`--deploy` / 界面里的「部署向导」）用**自己创建的 API Token** 调用 Cloudflare API，OAuth（wrangler 登录的那份令牌）读不了账号信息，不能拿来用。

创建路径：Cloudflare 控制台 → 右上头像 → **My Profile → API Tokens → Create Token → Create Custom Token**。

需要两个作用域的策略块：

| 作用域 | 权限 | 说明 |
| --- | --- | --- |
| 账号（Account） | `Workers Scripts` → **Edit** | 上传/覆盖 Worker 脚本（名 `gh`） |
| 账号（Account） | `Account Settings` → **Read** | 可选：向导里不填账号 ID 时才需要（否则自动读取账号 ID） |
| 区域（Zone） | `Zone` → **Read** | 按域名查 zone、轮询 zone 是否 active |
| 区域（Zone） | `DNS` → **Edit** | 绑定自定义域时自动建 DNS 记录（若你在面板手工加过，可省） |
| 区域（Zone） | `Workers Routes` → **Edit** | 把 `gh.<域名>` 绑到 Worker |

区域策略的资源范围：Include → Specific zone → 填你要部署的域名（如 `example.com`）；账号策略的资源范围：Include → 你的账号。

**不需要**勾的：`Workers KV`、`R2`、`AI`、`Containers`、`Workers Tail`、`Observability`、`Account DNS Settings`，以及 Developer Platform 里的 `Workers` 组（Metadata / Content Read-only / Editor / Admin）。
注意：Developer Platform 里 `Workers` 组（Metadata / Content Read-only / Editor / Admin）与 `Workers Scripts`（Read / Edit）是两组权限，只需要勾 `Workers Scripts → Edit`。


在「区域」作用域里搜不到 `Zone` / `DNS` / `Workers Routes` 时，说明当前策略块的作用域是「账号」，点「+ 添加策略」把作用域切到「区域」就会出现。

程序实际调用的接口（权限不够时日志会指出是哪一步失败）：

```
GET    /user/tokens/verify
GET    /accounts
GET    /zones?name=<域名>
POST   /zones                                  （zone 不存在时创建）
GET    /zones/<zoneId>                         （轮询 status 直到 active）
PUT    /accounts/<aid>/workers/scripts/gh      （multipart 上传 worker.js）
PUT    /accounts/<aid>/workers/domains         （绑定 gh.<域名>）
GET    /accounts/<aid>/workers/domains?per_page=100&page=N   （收集该域名下已有 Worker 自定义域，自动填入加速域名）
```

## GitHub 代理（内置在 cfip-client）

两种接入方式，改配置或点界面「设置」切换：

- **`githubWebProxyMode = proxy`（默认，推荐）**：完全不改 hosts。程序在 `127.0.0.1:8080` 提供 CONNECT 代理，并把 Windows 系统代理设为 `127.0.0.1:8080`（`ProxyServer` + `ProxyEnable`）。全部流量先进本地代理：勾选的域名在本地做 TLS 终结后转 Worker，其余按链式代理或直连转发；退出时自动撤销。
- **`githubWebProxyMode = hosts`**：把勾选域名写进 hosts 的 `# >>> github web proxy managed` 块指向 `127.0.0.1`（443 端口直接 TLS 终结）。`both` 表示两种同时用。

请求处理链：

1. 浏览器发起 TLS 握手（系统代理模式下先 CONNECT 到 8080；hosts 模式下直接连 443）
2. 程序用本地根证书签发的 github.com 证书完成 TLS 终结。**注意**：服务端必须只用 TLS 1.2（`SslProtocols.Tls12`），用 `Tls12|Tls13` 会让 Chrome 报 `ERR_SSL_VERSION_OR_CIPHER_MISMATCH`
3. 请求改写成 `https://gh.ifeng369.top/https://<原域名><原路径>` 发给 Worker，响应原样回传（含大文件流式转发）

「设置」对话框里可以逐个勾选域名：勾选的走代理，不勾的直连（hosts 代理块按勾选结果生成，证书 SAN 覆盖全部域名，改勾选不需要重装证书）。

界面：底部「GitHub代理」勾选即开关代理，日志区会打印每条转发记录（时间、方法、域名、状态码、大小、耗时）；「配置 → 代理设置…」里逐域名勾选与切换模式。关窗口收进托盘，退出时自动停止监听并清理 hosts 代理块/系统代理。

首次启用会把本地根证书装进「受信任的根证书颁发机构」（`gh-proxy-ca.pfx` 保存在程序目录，可随时删除并重装）。

注意事项：

- 代理必须运行：系统代理模式下程序退出会自动撤销系统代理，若异常残留会导致浏览器无法上网（重开程序或手动关闭系统代理即可）；hosts 模式下程序没开则 GitHub 无法访问。程序启动时会按配置自动启动；配置关闭或启动失败会自动清理 hosts 代理块
- 用 Windows schannel 的工具（curl / git）会因本地根证书没有吊销列表报 `0x80092012 无法检查吊销`：
  - `curl --ssl-no-revoke`
  - `git config --global http.schannelCheckRevoke false`（并把 `http.sslBackend` 设为 `schannel`，OpenSSL 不读 Windows 根证书库）
- 浏览器不受影响，无需任何设置

## 配置要点（config.ini）

| 键 | 默认 | 说明 |
| --- | --- | --- |
| `sourceUrls` | jsDelivr\|gh.ifeng369.top\|raw | CF IP 列表源，`|` 分隔依次回退 |
| `probeHost` / `probePath` | best-cf-ip.ifeng369.top / /cdn-cgi/trace | 探测目标 |
| `githubCheckPath` | https://api.github.com/rate_limit | 第二轮 GitHub 校验路径（403 会被剔除） |
| `concurrency` / `round2Concurrency` | 16 / 8 | 两轮探测并发 |
| `minPass` | 15 | 最少通过数 |
| `probeSamples` | 3 | 第二轮每个 IP 采样次数（TLS 取最小值、TTFB 取中位数，成功过半才算通过） |
| `adaptiveConcurrency` | true | 并发自适应：失败率高于 25% 自动降并发，低于 5% 再逐步加回 |
| `speedTestEnabled` / `speedTestPath` | true / raw.githubusercontent.com/torvalds/linux/master/kernel/sched/core.c | 吞吐测速开关与下载样本地址（经 Worker 代理下载） |
| `speedCapBytes` / `speedTop` / `speedConcurrency` | 524288 / 60 / 4 | 每个 IP 最多下载字节、测速 IP 个数（0 = 全部）、测速并发 |
| `speedBitsLimit` / `speedTimeLimitMs` | 4194304 / 6000 | 每个 IP 最多下载比特（≈512 KB）与最多耗时，达到即停 |
| `speedLimitAbort` | 3 | 连续 N 个 429 判定被限速，中止本轮测速（速度数据不可信时列表按延迟排序） |
| `speedTestAsync` | true | 测速在界面后台执行：列表先按分数出结果，每个 IP 测完即填「速度」，全部完成后按速度倒序重排 |
| `intervalMinutes` | 60 | 定时检测间隔 |
| `runOnStart` | false | 启动是否立刻跑一轮 |
| `repoOwner` / `repoName` | ifeng369 / best-cf-ip | 发布目标仓库（文件固定两个，见下） |
| `tokenDpapi` | — | GitHub PAT，程序内 DPAPI 加密保存 |
| `hostsEnabled` | true | 是否写 Cloudflare hosts 块 |
| `hostsDomains` | … | 写入 Cloudflare 块的域名列表 |
| `githubWebProxy` | true | 是否启用 GitHub 本地代理 |
| `githubWebProxyMode` | proxy | 接入方式：`proxy`（不写 hosts，用系统代理）/ `hosts` / `both` |
| `githubWebProxyPort` | 443 | hosts 模式的本地监听端口 |
| `githubProxyPort` | 8080 | CONNECT 代理端口，系统代理指向这里 |
| `githubProxyDomains` | 18 个域名 | 勾选走代理的域名，用竖线分隔，未列出的走直连 |
| `githubWebProxySystemProxy` | true | proxy 模式是否自动设置 Windows 系统代理（127.0.0.1:8080） |
| `githubChainProxy` | 空 | 链式代理 `host:port`：代理名单外的域名转发给它，留空则直连 |
| `githubChainBreaker` | true | 熔断：某 GitHub 域名连续失败后，冷却期内直接走链式代理（不经 Worker） |
| `githubChainBreakerFails` | 2 | 连续失败几次触发熔断（只计连接类错误与 429；超时、浏览器断开、5xx 不计） |
| `githubChainBreakerSeconds` | 300 | 熔断冷却秒数，期间该域名直连链式代理 |
| `githubWebProxyUpstream` | https://gh.ifeng369.top | Worker 上游（自动用 state.ini 里的测速结果直连 IP，请求失败即按列表切换，全失败才回落 DNS） |
| `githubWebProxyPinnedIp` | 空 | 固定 GitHub 代理优选 IP；右键「设为 GitHub 代理」时写入并保存，校验失败或不可用时自动取消并切回候选列表 |
| `githubSlowTtfbMs` / `githubSlowFails` | 5000 / 1 | 当前 IP 在滑动窗口内出现 N 次首字节超过该毫秒数，自动判定为慢并切换下一个候选 |
| `githubSlowWindowSeconds` | 60 | 慢响应滑动时间窗口；快请求不会清空窗口内已有的慢响应记录 |
| `githubSlowMinBytes` / `githubSlowMinKbps` | 65536 / 150 | 响应正文达到该字节数且吞吐低于该 KB/s 时同样判为慢响应 |
| `logKeepDays` | 14 | 日志保留天数 |

## 说明

- 编译用系统自带 `csc.exe`（`C:\Windows\Microsoft.NET\Framework64\v4.0.30319`），零第三方依赖
- 源码为 C# 5 语法（csc 4.8 默认），不能用 `out var`、不能在 catch 中 await
- 推送更新：`git -c http.version=HTTP/1.1 -c http.sslBackend=schannel push`（默认 OpenSSL 后端在本机会握手失败）
