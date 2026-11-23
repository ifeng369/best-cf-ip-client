# best-cf-ip client

Windows 托盘客户端（.NET Framework 4.x / WinForms / 单 exe），每小时：

1. 拉取上游候选列表（jsDelivr → gh.ifeng369.top → raw 依次回退）
2. 逐个复测：TCP → TLS → `GET /cdn-cgi/trace`（两轮，按延迟排序）
3. 生成 `best-cf-ip.txt`（格式与仓库 `scripts/update_best_cf_ip.py` 一致）并推送到 `ifeng369/best-cf-ip`
4. 用最优 IP 覆盖 hosts 里自己的标记块，刷新 DNS 并逐个域名校验

另有「GitHub Hosts更新」按钮（或 `--gh`）：为 github.com / api / codeload / raw / assets 这 5 个域名分别探测出可用 IP，写入独立的 `github direct managed` 标记块，实现 GitHub 直连（不走代理）。gist / avatars / objects 因为没有可靠的状态码特征能区分真假边缘，默认不写入 hosts。<

关闭窗口不退出，收进托盘继续按小时运行；托盘菜单可显示主界面 / 立即检测 / 退出。

## 文件

| 文件 | 说明 |
| --- | --- |
| `cfip-client.cs` | 全部源码（单文件） |
| `build.ps1` | 用系统自带 csc 编译，零第三方依赖 |
| `config.ini` | 配置（token 用 DPAPI 加密存本地） |
| `logs/cfip-YYYYMMDD.log` | 运行日志，保留 14 天 |
| `state.ini` | 上次运行结果（启动后直接显示，不重跑） |

定时完全由程序内部计时器负责（不开计划任务、不写服务）：启动即跑一轮，之后每 `intervalMinutes` 分钟一次；手动点检测则从点击时间重新计时。关闭窗口不退出，程序留在托盘继续跑。

## 编译 / 运行

```powershell
.\build.ps1
.\cfip-client.exe              # 带界面，常驻托盘
.\cfip-client.exe --once       # 跑一轮（检测+发布+hosts）后退出，用于手动验证或外部调度
.\cfip-client.exe --dry-run    # 只检测，不发布也不改 hosts
.\cfip-client.exe --no-hosts   # 不写 hosts
.\cfip-client.exe --gh         # 只更新 GitHub hosts 块后退出（约 20s）
```

程序需要管理员权限（写 hosts），exe 已内嵌 `requireAdministrator`；若想开机自启，把 exe 的快捷方式放进启动文件夹即可（登录时会弹一次 UAC）。

## 配置要点（config.ini）

| 键 | 默认 | 说明 |
| --- | --- | --- |
| `sourceUrls` | 三个镜像用 `\|` 分隔 | 逐个回退 |
| `probeHost` / `probePath` | `best-cf-ip.ifeng369.top` / `/cdn-cgi/trace` | 复测探针（纯边缘，不经过 worker） |
| `concurrency` | 32 | 并发探测数（实测 200 会因本机排队造成假超时，通过数反而变少） |
| `round2Top` | 0 | 第二轮复测数量，0 = 第一轮通过的全部复测 |
| `round2Concurrency` | 32 | 第二轮复测并发（比第一轮低，测得准） |
| `maxTtfbMs` | 6000 | 首字超时阈值 |
| `minPass` | 15 | 达标数不足则本轮作废，不覆盖远端 |
| `topN` | 0 | 写入文件的 IP 数量，0 = 通过的全部保留 |
| `tokenDpapi` | — | PAT 的 DPAPI 密文，用程序/脚本写入，不要手填明文 |
| `hostsDomains` | 15 个域名 | 用 `\|` 分隔 |
| `intervalMinutes` | 60 | 定时周期；手动检测后从手动时间重新计时 |
| `startMinimized` | false | 启动即最小化到托盘 |
| `githubDomains` | 5 个域名 | 用 `\|` 分隔，每个域名单独探测 |
| `githubDohUrls` | doh.pub | DoH 源（Google / Cloudflare / Quad9 与阿里、360 在国内会返回污染地址，不要加回来） |
| `githubMetaUrl` | `https://api.github.com/meta` | 官方 IP 段，作为候选补充 |
| `githubConcurrency` | 6 | GitHub 探测并发（写入 hosts 时用） |
| `githubProbeParallel` | 8 | gh-hosts 列表延迟检测并发上限（1~32，太大易把好 IP 误测成失败） |
| `githubExtraSources` | maxiaof、ineo6 两个 hosts 文件 | 额外 IP 源（标准 hosts 格式，`|` 分隔多个），拉取顺序 gh.ifeng369.top → jsDelivr → raw |
| `githubExtraCacheMinutes` | 30 | 额外源本地缓存 `gh-extra-cache.ini` 有效期，0 表示每次都拉 |
| `githubConnectTimeoutMs` / `githubHttpTimeoutMs` | 1500 / 3500 | GitHub 探测超时 |
| `githubAutoUpdate` | true | 定时刷新 GitHub hosts（false 则只能手点按钮或 `--gh`） |
| `githubHostsIps` | 3 | 每个域名写几条候选 IP，系统按顺序自动换 |
| `githubHostsRefreshMinutes` | 5 | GitHub hosts 独立复测间隔（分钟）；设 0 退回每小时随 CF 一轮 |

GitHub 探测规则：候选来自 上轮 IP + 种子 IP（20.6.7.17、20.205.243.168/165、140.82.112.3/113.3、185.199.x）+ DoH + 官方 meta 段；TCP → TLS（严格校验 SNI）→ 发请求（200 时读完响应体，能发现“探测通、传一半被掐”）；现用 IP 仍可用且不差于最优 2.2 倍就沿用；写入 hosts 后按域名逐个复验，失败优先退回上轮 IP。

## hosts 块

```text
# >>> best-cf-ip client managed (do not edit) >>>
104.17.157.241 gh.ifeng369.top
...
# <<< best-cf-ip client managed <<<
```

只动这一段，其余内容原样保留；改前备份到 `C:\Windows\System32\drivers\etc\backup\hosts.<时间>`（保留最近 5 份）。

GitHub 直连用另一段，互不影响：

```text
# >>> github direct managed (do not edit) >>>
57.155.223.240 github.com
20.205.243.168 api.github.com
...
# <<< github direct managed <<<
```
