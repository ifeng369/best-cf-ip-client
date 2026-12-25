# best-cf-ip-client（飞牛 fnOS 版）

飞牛 NAS 上的 Cloudflare 优选 IP 客户端：每小时从上游源拉取候选 IP，完成延迟与测速筛选后上传到 GitHub 仓库 `best-cf-ip`。

- 后端：ASP.NET Core（.NET 10，`server/`），纯 Linux 无头服务，无 Windows 依赖
- 前端：Vue 3 + TDesign（`web/`），构建产物由后端静态托管
- 打包：原生 fnOS FPK（`nas/fpk/` + `nas/build-fpk.sh`），支持应用内检查更新 / 下载 / 安装

## 目录结构

| 路径 | 说明 |
| --- | --- |
| `server/` | .NET 10 服务：探测管线、GitHub 发布、自更新、RPC/SSE、静态 UI |
| `web/` | Vue 3 + TDesign 前端，`src/views/IpsView.vue` 列表、`SettingsView.vue` 设置、`AboutView.vue` 关于/更新 |
| `nas/fpk/` | 飞牛 FPK 模板：`manifest`、`cmd/main` 启动脚本、`app/ui/config` 网关入口、图标 |
| `nas/build-fpk.sh` | 构建脚本：前端构建 + 服务端发布 + 组装 FPK（Linux / CI 运行） |
| `nas/update_fpk.sh` | 应用内更新脚本：备份数据 → 卸载旧包 → 安装新 fpk → 启动并等待健康检查 |
| `.github/workflows/release.yml` | 推送 `v*` 标签自动构建 FPK、生成 `latest.json`、创建 GitHub Release |
| `latest.json` | 更新清单格式模板 |

## 本地运行 / 调试

```powershell
dotnet run --project server                # 服务模式，默认 http://127.0.0.1:7989
dotnet run --project server -- selftest    # 格式解析/版本比较自检（不联网）
dotnet run --project server -- --dry-run   # 跑一轮探测，不发布
dotnet run --project server -- --once      # 跑一轮探测并发布到 GitHub

cd web; npm install; npm run dev           # 前端开发（:5173，直连后端）
```

环境变量：

| 变量 | 说明 |
| --- | --- |
| `CFIP_DATA_DIR` | 数据目录（默认 `TRIM_PKGVAR` → `/var/lib/cfip-client`） |
| `CFIP_UI_DIR` | 前端静态目录（默认 `<程序目录>/ui`） |
| `CFIP_BIND` | TCP 监听地址（默认 `http://127.0.0.1:7989`） |
| `CFIP_SOCKET` | Unix socket 监听（飞牛网关使用，设置后覆盖 `CFIP_BIND`） |
| `CFIP_GATEWAY_PREFIX` | 网关路径前缀（飞牛为 `/app/cfipclient`） |
| `CFIP_HEALTH_BIND` / `CFIP_HEALTH_PORT_FILE` | 独立健康检查监听与端口文件（供 `cmd/main` 探测） |
| `CFIP_RUN_ON_START=1` | 启动后立即触发一轮检测 |
| `CFIP_UPDATE_SCRIPT` | 覆盖自更新脚本路径（默认 `<程序目录>/update_fpk.sh`） |

## 构建 FPK

在 Linux（或 CI）执行：

```bash
bash nas/build-fpk.sh                     # 默认版本 1.0.0，amd64
CFIP_VERSION=v1.0.0 CFIP_ARCH=amd64 bash nas/build-fpk.sh
```

输出 `nas/build/cfipclient/*.fpk`，资产命名约定：`CfipClient-nas-{version}-amd64.fpk`。

## 配置要点

配置保存在数据目录的 `config.json`（界面「系统设置」可改），Token 保存在 `token.dat`（权限 0600，仅 root 可读，不显示原值）。

- 数据源：`sourceUrls` 每行一个上游列表源，依次回退
- 探测：两轮 TCP → TLS → `GET /cdn-cgi/trace`，第二轮多次采样复核，同机房 8% 容差，最少通过数 `minPass` 不足则作废本轮
- 测速：下载样本测速，按速度排序；连续 `speedLimitAbort` 个 429 中止测速改为按延迟排序
- 发布：GitHub Contents API 更新仓库内 `best-cf-ip.txt`，内容不变时跳过提交
- 定时：`intervalMinutes`（默认 60），`runOnStart` 启动即检测，状态与日志写入数据目录 `logs/`
- 下载加速：`downloadMode` 为 `prefix`（前缀镜像，默认 `https://gh.ifeng369.top/`）或 `proxy`（HTTP 代理），用于更新检查与更新包下载

## 更新机制

- 应用内「检查更新」读取 `releases/latest/download/latest.json`，按约定资产名 `CfipClient-nas-{version}-amd64.fpk` 下载
- 下载完成校验 SHA256 后，调用 `update_fpk.sh` 在该 fpk 上执行：`appcenter-cli stop/uninstall` → 清残留进程 → 恢复数据目录 → `install-fpk` → 启动并轮询健康检查
- 更新日志写入 `${DATA}/logs/update.log`（界面「更新日志」可看）

## 发布

推 `v*` 标签触发 `.github/workflows/release.yml`：构建 FPK → 上传 `nas-release` → 生成 `latest.json`、`SHA256SUMS.txt` → 创建 Release 并附上 `release-notes.md`。

```bash
git tag -a v1.0.0 -m "CfipClient v1.0.0"
git push origin main --follow-tags
```
