#!/bin/sh
# Cloudflare IP 优选客户端 - 飞牛 NAS 自更新助手
# 用法: sh nas/update_fpk.sh <fpk 路径>
# 由服务端 app.update.install 通过 setsid 脱离进程启动；数据目录为 TRIM_PKGVAR。
set -u

PKG="cfipclient"
LOG="/var/log/cfip-update.log"
DATA="${TRIM_PKGVAR:-/var/apps/cfipclient/var}"
DATA_LOG="${DATA}/logs/update.log"
FPK="${1:-}"

mkdir -p "$(dirname "$LOG")" 2>/dev/null
log() { echo "[$(date '+%Y-%m-%d %H:%M:%S')] $*" >> "$LOG" 2>/dev/null; echo "[$(date '+%Y-%m-%d %H:%M:%S')] $*" >> "$DATA_LOG" 2>/dev/null; }

find_cli() {
  for c in /usr/bin/appcenter-cli /usr/local/bin/appcenter-cli /usr/sbin/appcenter-cli /usr/local/sbin/appcenter-cli; do
    if [ -x "$c" ]; then echo "$c"; return 0; fi
  done
  command -v appcenter-cli 2>/dev/null || true
}

log "===== update helper start pid $$ ====="
[ -n "$FPK" ] || { log "missing fpk argument"; exit 2; }
[ -f "$FPK" ] || { log "fpk not found: $FPK"; exit 2; }
CLI="$(find_cli)"
[ -n "$CLI" ] || { log "appcenter-cli not found"; exit 2; }
log "fpk: $FPK"
log "data: $DATA"
log "cli: $CLI"

STAMP="$(date +%Y%m%d%H%M%S)"
BACKUP="${DATA}.bak-${STAMP}"
FPK_COPY="/tmp/cfipclient-update-${STAMP}.fpk"
cp -f "$FPK" "$FPK_COPY" 2>/dev/null || FPK_COPY="$FPK"

# 1. 备份数据目录（保留配置、日志）
if [ -d "$DATA" ]; then
  cp -a "$DATA" "$BACKUP" 2>/dev/null && log "data backup ok: $BACKUP"
fi

# 2. 停止并卸载旧版本
"$CLI" stop "$PKG" >> "$LOG" 2>&1; log "stop exit=$?"
"$CLI" uninstall "$PKG" >> "$LOG" 2>&1; log "uninstall exit=$?"
pkill -f "cfip-server" >> "$LOG" 2>&1 || true
pkill -f "cfip-client" >> "$LOG" 2>&1 || true
for i in $(seq 1 20); do
  pgrep -f "cfip-server" >/dev/null 2>&1 || break
  sleep 0.5
done

# 3. 恢复数据
if [ -d "$BACKUP" ]; then
  mkdir -p "$DATA"
  cp -a "$BACKUP/." "$DATA/" 2>/dev/null && log "data restored"
  rm -rf "$BACKUP"
fi

# 4. 安装新包
"$CLI" install-fpk "$FPK_COPY" >> "$LOG" 2>&1; log "install-fpk exit=$?"
if [ -f /var/apps/${PKG}/manifest ]; then
  log "installed version=$(grep '^version=' /var/apps/${PKG}/manifest | head -n 1 | cut -d= -f2)"
fi

# 5. 确保服务启动
for attempt in $(seq 1 6); do
  "$CLI" start "$PKG" >> "$LOG" 2>&1
  PORT="$(cat "${DATA}/health.port" 2>/dev/null || true)"
  if [ -n "$PORT" ] && curl -fsS --max-time 2 "http://127.0.0.1:${PORT}/api/health" >/dev/null 2>&1; then
    log "service healthy on attempt $attempt"
    break
  fi
  sleep 2
done

rm -f "$FPK_COPY" "$FPK"
log "===== update helper done ====="
exit 0
