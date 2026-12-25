export type PageKey = 'ips' | 'settings' | 'about';

export interface IpRow {
  addr: string;
  ip: string;
  port: number;
  country: string;
  colo: string;
  connectMs: number;
  tlsMs: number;
  ttfbMs: number;
  speedKbps: number;
  rank: number;
}

export interface StateData {
  lastRunAt: string;
  lastDurationSec: number;
  lastSuccess: boolean;
  lastError: string;
  candidates: number;
  round1Pass: number;
  round2Pass: number;
  published: number;
  publishState: string;
  bestIp: string;
  bestColo: string;
  bestAddr: string;
  bestScore: number;
  text: string;
  rows: IpRow[];
}

export interface RunProgress {
  running: boolean;
  phase: string;
  round: number;
  done: number;
  total: number;
  message: string;
  startedAt: string;
}

export interface LogLine {
  time: string;
  level: string;
  message: string;
}

export interface AppInfo {
  version: string;
  dataDir: string;
  uiDir: string;
  platform: string;
  repo: string;
  tokenConfigured: boolean;
  updateScript: string;
  gitHubConfigured: boolean;
}

export interface UpdateAsset {
  name: string;
  url: string;
  size: number;
  sha256: string;
}

export interface UpdateRelease {
  version: string;
  tag: string;
  notes: string;
  pageUrl: string;
  asset: UpdateAsset | null;
}

export interface UpdateResult {
  currentVersion: string;
  latestVersion: string | null;
  hasUpdate: boolean;
  release: UpdateRelease | null;
}

export interface UpdateProgress {
  version: string;
  phase: 'downloading' | 'done' | 'error' | string;
  received: number;
  total: number;
  percent: number;
  error?: string;
}

export interface ConfigData {
  sourceUrls: string[];
  probeHost: string;
  probePath: string;
  concurrency: number;
  round2Concurrency: number;
  connectTimeoutMs: number;
  httpTimeoutMs: number;
  probeBudgetMs: number;
  maxTtfbMs: number;
  minPass: number;
  probeSamples: number;
  adaptiveConcurrency: boolean;
  speedTestEnabled: boolean;
  speedTestPath: string;
  speedCapBytes: number;
  speedBitsLimit: number;
  speedTimeLimitMs: number;
  speedLimitAbort: number;
  speedTop: number;
  speedConcurrency: number;
  repoOwner: string;
  repoName: string;
  repoBranch: string;
  commitMessage: string;
  intervalMinutes: number;
  runOnStart: boolean;
  logKeepDays: number;
  downloadMode: 'prefix' | 'proxy';
  downloadPrefix: string;
  downloadProxy: string;
  autoCheckAppUpdate: boolean;
}

export interface StateSnapshot {
  state: StateData;
  progress: RunProgress;
  nextRunAt: string;
  appUpdate: UpdateResult | null;
}
