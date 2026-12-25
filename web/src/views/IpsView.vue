<script setup lang="ts">
import { computed } from 'vue';
import { PlayCircleIcon, TimeIcon, UploadIcon } from 'tdesign-icons-vue-next';
import { copyText, runNow, state } from '@/stores/app';
import { formatMs, formatSpeed } from '@/utils/format';
import type { IpRow } from '@/types';

const s = computed(() => state.stateData);
const running = computed(() => state.progress.running);
const pct = computed(() => {
  const p = state.progress;
  if (!p.total) return 0;
  return Math.min(100, Math.round((p.done / p.total) * 100));
});

function publishLabel(v: string) {
  if (v === 'pushed') return '已上传';
  if (v === 'unchanged') return '内容未变';
  if (v === 'skipped') return '未发布';
  return v || '-';
}

const columns = [
  { colKey: 'rank', title: '#', width: 56 },
  { colKey: 'addr', title: 'IP:端口', minWidth: 190 },
  { colKey: 'country', title: '国家', width: 70 },
  { colKey: 'colo', title: '机房', width: 80 },
  { colKey: 'tlsMs', title: 'TLS', width: 80 },
  { colKey: 'ttfbMs', title: 'TTFB', width: 80 },
  { colKey: 'speedKbps', title: '速度', width: 90 },
  { colKey: 'addr', title: '操作', width: 70, cell: 'copy' }
];

const data = computed<IpRow[]>(() => s.value?.rows ?? []);
</script>

<template>
  <section class="ips-view">
    <div class="card status-card">
      <div class="card-head">
        <div class="card-title">优选状态</div>
        <div class="head-actions">
          <span class="runtime" :class="{ on: running }">
            <span class="runtime-dot"></span>
            {{ running ? '检测中' : '空闲' }}
          </span>
          <t-button variant="text" theme="primary" size="small" @click="state.logsOpen = true">
            <template #icon><TimeIcon /></template>
            日志
          </t-button>
          <t-button theme="primary" size="small" :loading="state.busy.run || running" :disabled="running" @click="runNow">
            <template #icon><PlayCircleIcon /></template>
            立即检测
          </t-button>
        </div>
      </div>

      <div class="status-grid">
        <div class="stat">
          <div class="stat-label">上次检测</div>
          <div class="stat-value">{{ s?.lastRunAt || '从未运行' }}</div>
        </div>
        <div class="stat">
          <div class="stat-label">检测结果</div>
          <div class="stat-value" :class="s ? (s.lastSuccess ? 'ok' : 'bad') : ''">
            {{ s ? (s.lastSuccess ? `成功 · ${s.rows.length} 个可用` : s.lastError || '失败') : '-' }}
          </div>
        </div>
        <div class="stat">
          <div class="stat-label">最优 IP</div>
          <div class="stat-value">
            <span v-if="s?.bestAddr" class="mono">{{ s.bestAddr }}</span>
            <span v-if="s?.bestColo" class="muted"> · {{ s.bestColo }}</span>
            <span v-else class="muted">-</span>
          </div>
        </div>
        <div class="stat">
          <div class="stat-label">GitHub 上传</div>
          <div class="stat-value" :class="s?.publishState === 'pushed' || s?.publishState === 'unchanged' ? 'ok' : ''">
            <UploadIcon class="stat-icon" />
            {{ publishLabel(s?.publishState ?? '') }}
          </div>
        </div>
        <div class="stat">
          <div class="stat-label">下次执行</div>
          <div class="stat-value">{{ state.nextRunAt || '-' }}</div>
        </div>
        <div class="stat">
          <div class="stat-label">候选 / 通过</div>
          <div class="stat-value">
            <template v-if="s">{{ s.candidates }} / {{ s.round1Pass }}</template>
            <template v-else>-</template>
          </div>
        </div>
      </div>

      <div v-if="running" class="progress-box">
        <div class="progress-head">
          <span>第 {{ state.progress.round || 1 }} 轮探测</span>
          <span>{{ state.progress.done }} / {{ state.progress.total }}（{{ pct }}%）</span>
        </div>
        <t-progress theme="line" :percentage="pct" :label="false" />
      </div>
    </div>

    <div class="card table-card">
      <div class="card-head">
        <div class="card-title">
          优选列表
          <span v-if="data.length" class="count">{{ data.length }}</span>
        </div>
      </div>

      <div v-if="!data.length" class="empty-state">
        <div class="empty-title">还没有检测结果</div>
        <div class="empty-desc">点击「立即检测」跑一轮，或等待每小时的自动检测。</div>
      </div>

      <t-table
        v-else
        class="ip-table"
        row-key="addr"
        :data="data"
        :columns="columns"
        size="small"
        :hover="true"
        :stripe="false"
      >
        <template #tlsMs="{ row }">{{ formatMs(row.tlsMs) }}</template>
        <template #ttfbMs="{ row }">{{ formatMs(row.ttfbMs) }}</template>
        <template #speedKbps="{ row }">{{ formatSpeed(row.speedKbps) }}</template>
        <template #colo="{ row }">{{ row.colo || '-' }}</template>
        <template #copy="{ row }">
          <t-button variant="text" theme="primary" size="small" @click="copyText(row.addr)">复制</t-button>
        </template>
      </t-table>
    </div>
  </section>
</template>

<style scoped>
.ips-view {
  display: flex;
  flex-direction: column;
  gap: 14px;
  min-height: 100%;
}

.status-card,
.table-card {
  padding: 20px;
}

.card-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 16px;
  min-height: 28px;
  margin-bottom: 15px;
}

.card-title {
  display: flex;
  align-items: center;
  gap: 8px;
  font-size: 16px;
  font-weight: 600;
  color: var(--text-1);
}

.count {
  min-width: 20px;
  height: 20px;
  padding: 0 6px;
  border-radius: 10px;
  background: var(--brand-soft);
  color: var(--brand);
  font-size: 12px;
  font-weight: 600;
  display: inline-flex;
  align-items: center;
  justify-content: center;
}

.head-actions {
  display: flex;
  align-items: center;
  gap: 8px;
}

.runtime {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  color: #8a94a6;
  font-size: 12.5px;
  margin-right: 4px;
}

.runtime-dot {
  width: 7px;
  height: 7px;
  border-radius: 50%;
  background: #c2c9d6;
}

.runtime.on {
  color: #00875a;
}

.runtime.on .runtime-dot {
  background: #00a870;
  box-shadow: 0 0 0 3px rgba(0, 168, 112, 0.12);
}

.status-grid {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: 12px;
}

@media (max-width: 900px) {
  .status-grid {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
}

.stat {
  padding: 12px 14px;
  border: 1px solid #eef0f4;
  border-radius: 10px;
  background: #fafbfe;
  min-width: 0;
}

.stat-label {
  font-size: 12px;
  color: var(--text-3);
  margin-bottom: 6px;
}

.stat-value {
  font-size: 13.5px;
  color: var(--text-1);
  display: flex;
  align-items: center;
  gap: 4px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.stat-value.ok {
  color: #00875a;
}

.stat-value.bad {
  color: #d54941;
}

.stat-icon {
  font-size: 14px;
}

.mono {
  font-family: 'Cascadia Mono', Consolas, monospace;
}

.muted {
  color: var(--text-3);
}

.progress-box {
  margin-top: 14px;
}

.progress-head {
  display: flex;
  justify-content: space-between;
  font-size: 12px;
  color: var(--text-3);
  margin-bottom: 6px;
}

.empty-state {
  padding: 40px 0 28px;
  text-align: center;
}

.empty-title {
  font-size: 14px;
  color: var(--text-2);
  font-weight: 600;
}

.empty-desc {
  margin-top: 6px;
  font-size: 12px;
  color: var(--text-3);
}

.ip-table :deep(.t-table) {
  font-size: 10px !important;
}

.ip-table :deep(.t-table th),
.ip-table :deep(.t-table td) {
  font-size: 10px !important;
  padding: 5px 8px !important;
}

.ip-table :deep(.t-table .t-table__cell),
.ip-table :deep(.t-table th .t-table__cell) {
  font-size: 10px !important;
}

.ip-table :deep(.t-button) {
  font-size: 10px !important;
}
</style>
