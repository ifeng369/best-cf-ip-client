export function errorMessage(error: unknown): string {
  if (error instanceof Error) return error.message;
  if (typeof error === 'string') return error;
  return '操作失败，请重试';
}

export function shortPath(path: string, max = 52): string {
  if (!path) return '';
  if (path.length <= max) return path;
  const sep = path.includes('\\') ? '\\' : '/';
  const parts = path.split(sep);
  if (parts.length <= 3) return path;
  return `${parts[0]}${sep}...${sep}${parts.slice(-2).join(sep)}`;
}

export function formatSpeed(kbps: number): string {
  if (!kbps || kbps <= 0) return '-';
  if (kbps >= 1024) return `${(kbps / 1024).toFixed(1)}M`;
  return `${Math.round(kbps)}K`;
}

export function formatMs(ms: number): string {
  if (!ms || ms <= 0) return '-';
  return `${Math.round(ms)}ms`;
}

export function formatDateTime(value: string | null): string {
  if (!value) return '-';
  const date = new Date(value.replace(' ', 'T'));
  if (Number.isNaN(date.getTime())) return value;
  return date.toLocaleString('zh-CN', { hour12: false });
}
