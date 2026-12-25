import { emit } from './events';
import type { AppInfo, ConfigData, LogLine, StateSnapshot, UpdateAsset, UpdateResult } from '@/types';

// 网关前缀下也工作：/app/cfipclient/ → /app/cfipclient/
const httpBase = (() => {
  const path = window.location.pathname;
  let base = '/';
  if (path.endsWith('/')) base = path;
  else if (path.endsWith('/index.html')) base = path.slice(0, -'index.html'.length);
  else if (!path.includes('.')) base = `${path}/`;
  else base = path.slice(0, path.lastIndexOf('/') + 1);
  // 前端 dev 模式（vite :5173）直连后端
  if (window.location.port === '5173') return '/';
  return base;
})();

let reqId = 0;

async function rpc<T>(method: string, params: Record<string, unknown> = {}): Promise<T> {
  const id = ++reqId;
  const resp = await fetch(`${httpBase}api/rpc`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ id, method, params })
  });
  if (!resp.ok) throw new Error(`请求失败 HTTP ${resp.status}`);
  const data = await resp.json();
  if (!data.ok) throw new Error(data.error || `${method} 调用失败`);
  return data.result as T;
}

let source: EventSource | null = null;

function connectEvents() {
  if (source) return;
  source = new EventSource(`${httpBase}api/events`);
  source.onmessage = (event) => {
    try {
      const payload = JSON.parse(event.data);
      if (payload && typeof payload.name === 'string') emit(payload.name, payload.data);
    } catch {
      /* ignore malformed frames */
    }
  };
  source.onerror = () => {
    // 由浏览器自动重连；服务重启后会恢复
  };
}

connectEvents();

export const api = {
  info: () => rpc<AppInfo>('app.info'),
  state: () => rpc<StateSnapshot>('state.get'),
  config: () => rpc<{ config: ConfigData; tokenConfigured: boolean }>('config.get'),
  setConfig: (config: ConfigData) => rpc<{ saved: boolean }>('config.set', { config }),
  setToken: (token: string) => rpc<{ ok: boolean }>('token.set', { token }),
  clearToken: () => rpc<{ ok: boolean }>('token.clear'),
  runNow: () => rpc<{ ok: boolean; started: boolean }>('runNow'),
  logs: (limit = 300) => rpc<{ lines: LogLine[] }>('logs.read', { limit }),
  checkAppUpdate: () => rpc<UpdateResult>('app.update.check'),
  downloadAppUpdate: (asset: UpdateAsset, version: string) =>
    rpc<{ version: string; path: string }>('app.update.download', {
      name: asset.name,
      url: asset.url,
      size: asset.size,
      sha256: asset.sha256,
      version
    }),
  installAppUpdate: (path: string) => rpc<{ ok: boolean; restarting: boolean; logPath: string }>('app.update.install', { path }),
  appUpdateLog: () => rpc<{ path: string; content: string }>('app.update.log'),
  appUpdateDownloadProgress: () => rpc<UpdateProgress | null>('app.update.downloadProgress')
};
