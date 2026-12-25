import { reactive } from 'vue';
import { MessagePlugin } from 'tdesign-vue-next';
import { api } from '@/api/bridge';
import { on } from '@/api/events';
import type {
  AppInfo,
  ConfigData,
  LogLine,
  RunProgress,
  StateData,
  UpdateProgress,
  UpdateResult
} from '@/types';
import { errorMessage } from '@/utils/format';

export const state = reactive({
  page: 'ips' as 'ips' | 'settings' | 'about',
  info: null as AppInfo | null,
  stateData: null as StateData | null,
  progress: { running: false, phase: 'idle', round: 0, done: 0, total: 0, message: '', startedAt: '' } as RunProgress,
  nextRunAt: '',
  config: null as ConfigData | null,
  tokenConfigured: false,
  logsOpen: false,
  logs: [] as LogLine[],
  busy: { run: false, save: false },
  appUpdate: null as UpdateResult | null,
  appUpdateChecking: false,
  appUpdateProgress: null as UpdateProgress | null,
  appUpdatePath: ''
});

export function navigate(page: 'ips' | 'settings' | 'about') {
  state.page = page;
}

export function onUpdateProgress(p: UpdateProgress) {
  state.appUpdateProgress = p;
}

on('progress', (p: RunProgress) => {
  state.progress = p;
});
on('state', (s: StateData) => {
  state.stateData = s;
});
on('schedule', (s: { nextRunAt: string; running: boolean }) => {
  state.nextRunAt = s.nextRunAt;
});
on('log', (line: LogLine) => {
  state.logs = [...state.logs.slice(-600), line];
});
on('app.updateProgress', (p: UpdateProgress) => {
  state.appUpdateProgress = p;
});

export async function initApp() {
  try {
    const [info, snap] = await Promise.all([api.info(), api.state()]);
    state.info = info;
    applySnapshot(snap);
    if (info.tokenConfigured) state.tokenConfigured = true;
    void loadConfig();
    window.setInterval(() => { void refreshState(); }, 1500);
    if (state.config?.autoCheckAppUpdate !== false) {
      void checkAppUpdate(false);
    }
  } catch (error) {
    console.error('init failed', error);
    MessagePlugin.error({ content: `初始化失败：${errorMessage(error)}`, duration: 6000 });
  }
}

function applySnapshot(snap: any) {
  if (snap.state) state.stateData = snap.state;
  if (snap.progress) state.progress = snap.progress;
  if (snap.nextRunAt) state.nextRunAt = snap.nextRunAt;
  if (snap.appUpdate) state.appUpdate = snap.appUpdate;
}

export async function refreshState() {
  try {
    applySnapshot(await api.state());
  } catch {
    /* ignore poll errors */
  }
}

export async function loadConfig() {
  try {
    const result = await api.config();
    state.config = result.config;
    state.tokenConfigured = result.tokenConfigured;
  } catch (error) {
    MessagePlugin.error({ content: `读取配置失败：${errorMessage(error)}`, duration: 5000 });
  }
}

export async function saveConfig(config: ConfigData) {
  state.busy.save = true;
  try {
    await api.setConfig(config);
    state.config = { ...config };
    MessagePlugin.success('配置已保存');
    return true;
  } catch (error) {
    MessagePlugin.error({ content: `保存失败：${errorMessage(error)}`, duration: 5000 });
    return false;
  } finally {
    state.busy.save = false;
  }
}

export async function saveToken(token: string) {
  try {
    await api.setToken(token);
    state.tokenConfigured = true;
    MessagePlugin.success('Token 已保存');
    return true;
  } catch (error) {
    MessagePlugin.error({ content: `保存 Token 失败：${errorMessage(error)}`, duration: 5000 });
    return false;
  }
}

export async function runNow() {
  if (state.progress.running) return;
  state.busy.run = true;
  try {
    await api.runNow();
    state.progress = { ...state.progress, running: true, phase: 'prepare', message: '已启动' };
  } catch (error) {
    MessagePlugin.warning({ content: errorMessage(error), duration: 5000 });
  } finally {
    state.busy.run = false;
  }
}

export async function loadLogs(limit = 300) {
  try {
    const result = await api.logs(limit);
    state.logs = result.lines;
  } catch {
    /* ignore */
  }
}

export async function copyText(text: string, toast = '已复制') {
  try {
    await navigator.clipboard.writeText(text);
    MessagePlugin.success({ content: toast, duration: 1500 });
  } catch {
    MessagePlugin.warning('复制失败');
  }
}

export async function checkAppUpdate(manual = false) {
  if (state.appUpdateChecking) return null;
  state.appUpdateChecking = true;
  try {
    const result = await api.checkAppUpdate();
    state.appUpdate = result;
    if (manual) {
      if (result.hasUpdate) {
        MessagePlugin.info(`发现 CF 优选 IP 新版本 v${result.latestVersion}`);
      } else {
        MessagePlugin.success('当前已是最新版本');
      }
    }
    return result;
  } catch (error) {
    if (manual) MessagePlugin.error({ content: `检查更新失败：${errorMessage(error)}`, duration: 6000 });
    return null;
  } finally {
    state.appUpdateChecking = false;
  }
}

export async function downloadAppUpdate() {
  const release = state.appUpdate?.release;
  const asset = release?.asset;
  if (!release || !asset) {
    MessagePlugin.warning('当前没有可下载的更新包');
    return;
  }
  if (state.appUpdateProgress?.phase === 'downloading') return;
  state.appUpdatePath = '';
  state.appUpdateProgress = { version: release.version, phase: 'downloading', received: 0, total: asset.size, percent: 0 };
  const poll = window.setInterval(async () => {
    try {
      const p = await api.appUpdateDownloadProgress();
      if (p && p.phase === 'downloading') state.appUpdateProgress = p;
    } catch { /* ignore */ }
  }, 500);
  try {
    const result = await api.downloadAppUpdate(asset, release.version);
    state.appUpdatePath = result.path;
    state.appUpdateProgress = { version: release.version, phase: 'done', received: asset.size, total: asset.size, percent: 100 };
    MessagePlugin.success('更新包已下载完成');
  } catch (error) {
    state.appUpdateProgress = {
      version: release.version,
      phase: 'error',
      received: 0,
      total: asset.size,
      percent: 0,
      error: errorMessage(error)
    };
    MessagePlugin.error({ content: `更新下载失败：${errorMessage(error)}`, duration: 6000 });
  } finally {
    window.clearInterval(poll);
  }
}

export async function installAppUpdate() {
  if (!state.appUpdatePath) {
    MessagePlugin.warning('请先下载新版本');
    return;
  }
  MessagePlugin.info({ content: '正在安装更新，页面可能短暂断开…', duration: 3000 });
  try {
    const result = await api.installAppUpdate(state.appUpdatePath);
    void result;
    void waitForUpdate(state.appUpdate?.latestVersion ?? '');
  } catch (error) {
    MessagePlugin.error({ content: `安装更新失败：${errorMessage(error)}`, duration: 6000 });
  }
}

async function waitForUpdate(target: string) {
  const start = Date.now();
  while (Date.now() - start < 180000) {
    await new Promise((resolve) => window.setTimeout(resolve, 3000));
    try {
      const info = await api.info();
      if (!target || compareVersions(info.version, target) >= 0) {
        window.location.reload();
        return;
      }
    } catch {
      /* service is restarting */
    }
  }
  MessagePlugin.warning({ content: '更新超时，请点击「更新日志」查看原因', duration: 8000 });
}

export function compareVersions(a: string | null | undefined, b: string | null | undefined): number {
  if (!a && !b) return 0;
  if (!a) return -1;
  if (!b) return 1;
  const pa = a.split(/[.-]/).map((n) => parseInt(n, 10) || 0);
  const pb = b.split(/[.-]/).map((n) => parseInt(n, 10) || 0);
  for (let i = 0; i < Math.max(pa.length, pb.length); i++) {
    const x = pa[i] ?? 0;
    const y = pb[i] ?? 0;
    if (x !== y) return x - y;
  }
  return 0;
}
