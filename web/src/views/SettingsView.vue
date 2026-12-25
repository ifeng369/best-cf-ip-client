<script setup lang="ts">
import { onMounted, reactive, ref, watch } from 'vue';
import { MessagePlugin } from 'tdesign-vue-next';
import { loadConfig, saveConfig, saveToken, state } from '@/stores/app';
import { errorMessage, shortPath } from '@/utils/format';
import type { ConfigData } from '@/types';

const form = reactive<ConfigData>({} as ConfigData);
const token = ref('');
const tokenDirty = ref(false);

function fill(cfg: ConfigData) {
  Object.assign(form, JSON.parse(JSON.stringify(cfg)));
}

watch(
  () => state.config,
  (cfg) => {
    if (cfg) fill(cfg);
  },
  { immediate: true }
);

const proxyModeOptions = [
  { label: '前缀加速', value: 'prefix' },
  { label: '代理加速', value: 'proxy' }
];

const savedEndpoint = () => (form.downloadMode === 'proxy' ? form.downloadProxy : form.downloadPrefix);

onMounted(() => {
  if (!state.config) void loadConfig();
});

function onSave() {
  if (form.downloadMode === 'proxy' && !form.downloadProxy.trim()) {
    MessagePlugin.warning('代理加速需要填写代理地址，例如 http://127.0.0.1:7890');
    return;
  }
  const payload: ConfigData = {
    ...form,
    sourceUrls: (form.sourceUrls as unknown as string[])
      .map((s) => s.trim())
      .filter((s) => s.length > 0),
    repoOwner: form.repoOwner.trim(),
    repoName: form.repoName.trim(),
    repoBranch: form.repoBranch.trim() || 'main',
    probeHost: form.probeHost.trim(),
    probePath: form.probePath.trim() || '/cdn-cgi/trace',
    downloadPrefix: form.downloadPrefix.trim(),
    downloadProxy: form.downloadProxy.trim()
  };
  void saveConfig(payload);
}

async function onSaveToken() {
  const value = token.value.trim();
  if (!value) {
    MessagePlugin.warning('请填写 GitHub Token');
    return;
  }
  const ok = await saveToken(value);
  if (ok) {
    token.value = '';
  }
}

function onSaveProxy() {
  void onSave();
}
</script>

<template>
  <section class="settings-view">
    <div class="card pane">
      <div class="pane-title">数据源与探测</div>

      <div class="field">
        <label class="field-label">上游源地址</label>
        <t-textarea
          v-model="form.sourceUrls"
          :autosize="{ minRows: 3, maxRows: 6 }"
          placeholder="每行一个源地址，依次回退"
        />
        <div class="field-desc">每行一个，按顺序尝试，第一个可用源生效。默认 jsDelivr 列表源。</div>
      </div>

      <div class="field-row">
        <div class="field">
          <label class="field-label">探测域名</label>
          <t-input v-model="form.probeHost" placeholder="speed.cloudflare.com" />
        </div>
        <div class="field">
          <label class="field-label">探测路径</label>
          <t-input v-model="form.probePath" placeholder="/cdn-cgi/trace" />
        </div>
      </div>

      <div class="field-row four">
        <div class="field">
          <label class="field-label">第一轮并发</label>
          <t-input-number v-model="form.concurrency" :min="1" :max="128" theme="normal" />
        </div>
        <div class="field">
          <label class="field-label">第二轮并发</label>
          <t-input-number v-model="form.round2Concurrency" :min="1" :max="64" theme="normal" />
        </div>
        <div class="field">
          <label class="field-label">最少通过数</label>
          <t-input-number v-model="form.minPass" :min="1" :max="500" theme="normal" />
        </div>
        <div class="field">
          <label class="field-label">第二轮采样</label>
          <t-input-number v-model="form.probeSamples" :min="1" :max="5" theme="normal" />
        </div>
      </div>

      <div class="field-row four">
        <div class="field">
          <label class="field-label">连接超时 ms</label>
          <t-input-number v-model="form.connectTimeoutMs" :min="100" :max="10000" theme="normal" />
        </div>
        <div class="field">
          <label class="field-label">HTTP 超时 ms</label>
          <t-input-number v-model="form.httpTimeoutMs" :min="1000" :max="30000" theme="normal" />
        </div>
        <div class="field">
          <label class="field-label">总预算 ms</label>
          <t-input-number v-model="form.probeBudgetMs" :min="1000" :max="60000" theme="normal" />
        </div>
        <div class="field">
          <label class="field-label">最大 TTFB ms</label>
          <t-input-number v-model="form.maxTtfbMs" :min="500" :max="30000" theme="normal" />
        </div>
      </div>

      <div class="switch-row">
        <span class="field-label">并发自适应</span>
        <t-switch v-model="form.adaptiveConcurrency" size="small" />
        <span class="field-label">测速</span>
        <t-switch v-model="form.speedTestEnabled" size="small" />
        <span class="field-label">启动即检测</span>
        <t-switch v-model="form.runOnStart" size="small" />
      </div>
    </div>

    <div class="card pane">
      <div class="pane-title">测速</div>
      <div class="field-row">
        <div class="field">
          <label class="field-label">测速路径</label>
          <t-input v-model="form.speedTestPath" placeholder="/__down?bytes=1048576" />
        </div>
        <div class="field">
          <label class="field-label">测速并发</label>
          <t-input-number v-model="form.speedConcurrency" :min="1" :max="32" theme="normal" />
        </div>
      </div>
      <div class="field-row four">
        <div class="field">
          <label class="field-label">单 IP 字节上限</label>
          <t-input-number v-model="form.speedCapBytes" :min="32768" :max="16777216" theme="normal" />
        </div>
        <div class="field">
          <label class="field-label">比特上限</label>
          <t-input-number v-model="form.speedBitsLimit" :min="300000" :max="104857600" theme="normal" />
        </div>
        <div class="field">
          <label class="field-label">耗时上限 ms</label>
          <t-input-number v-model="form.speedTimeLimitMs" :min="1000" :max="30000" theme="normal" />
        </div>
        <div class="field">
          <label class="field-label">测速个数</label>
          <t-input-number v-model="form.speedTop" :min="0" :max="500" theme="normal" />
        </div>
      </div>
      <div class="field-row four">
        <div class="field">
          <label class="field-label">连续 429 中止</label>
          <t-input-number v-model="form.speedLimitAbort" :min="0" :max="20" theme="normal" />
        </div>
      </div>
    </div>

    <div class="card pane">
      <div class="pane-title">GitHub 发布</div>
      <div class="field-row three">
        <div class="field">
          <label class="field-label">仓库 owner</label>
          <t-input v-model="form.repoOwner" placeholder="ifeng369" />
        </div>
        <div class="field">
          <label class="field-label">仓库名</label>
          <t-input v-model="form.repoName" placeholder="best-cf-ip" />
        </div>
        <div class="field">
          <label class="field-label">分支</label>
          <t-input v-model="form.repoBranch" placeholder="main" />
        </div>
      </div>
      <div class="field">
        <label class="field-label">提交信息</label>
        <t-input v-model="form.commitMessage" placeholder="chore: update best-cf-ip.txt [skip ci]" />
      </div>
      <div class="field">
        <label class="field-label">GitHub Token</label>
        <div class="token-row">
          <t-input
            v-model="token"
            type="password"
            :placeholder="state.tokenConfigured ? '已配置，输入新值可覆盖（不显示原值）' : 'ghp_... 或 github_pat_...'"
          />
          <t-button variant="outline" size="small" @click="onSaveToken">保存 Token</t-button>
        </div>
        <div class="field-desc">
          公开仓库需 Fine-grained PAT 的 Contents: Read and write；只写不读，保存在本机数据目录（仅 root 可读）。
        </div>
      </div>
    </div>

    <div class="card pane">
      <div class="pane-title">定时与下载加速</div>
      <div class="field-row four">
        <div class="field">
          <label class="field-label">检测间隔（分钟）</label>
          <t-input-number v-model="form.intervalMinutes" :min="1" :max="1440" theme="normal" />
        </div>
        <div class="field">
          <label class="field-label">日志保留天数</label>
          <t-input-number v-model="form.logKeepDays" :min="1" :max="90" theme="normal" />
        </div>
      </div>

      <div class="field">
        <label class="field-label">下载加速</label>
        <div class="proxy-input">
          <t-select v-model="form.downloadMode" class="proxy-select" size="small" :options="proxyModeOptions" />
          <t-input
            v-if="form.downloadMode === 'proxy'"
            v-model="form.downloadProxy"
            size="small"
            placeholder="http://127.0.0.1:7890"
            clearable
          />
          <t-input
            v-else
            v-model="form.downloadPrefix"
            size="small"
            placeholder="https://gh.ifeng369.top/"
            clearable
          />
          <t-button variant="outline" size="small" @click="onSaveProxy">保存</t-button>
        </div>
        <div class="field-desc">客户端与 NAS FPK 更新检查/下载使用该加速方式；前缀模式留空时使用 GitHub 直连。</div>
      </div>

      <div class="switch-row">
        <span class="field-label">启动自动检查客户端更新</span>
        <t-switch v-model="form.autoCheckAppUpdate" size="small" />
      </div>

      <div class="field">
        <label class="field-label">数据目录</label>
        <div class="path-value" :title="state.info?.dataDir">
          {{ shortPath(state.info?.dataDir || '') }}
        </div>
      </div>
    </div>

    <div class="save-bar">
      <t-button theme="primary" size="medium" :loading="state.busy.save" @click="onSave">保存配置</t-button>
    </div>
  </section>
</template>

<style scoped>
.settings-view {
  display: flex;
  flex-direction: column;
  gap: 14px;
  padding-bottom: 8px;
}

.pane {
  padding: 20px;
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.pane-title {
  font-size: 16px;
  font-weight: 600;
  color: var(--text-1);
}

.field {
  display: flex;
  flex-direction: column;
  gap: 6px;
  min-width: 0;
}

.field-label {
  font-size: 12.5px;
  color: var(--text-2);
}

.field-desc {
  font-size: 11.5px;
  color: var(--text-3);
  line-height: 1.6;
}

.field-row {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 12px;
}

.field-row.three {
  grid-template-columns: repeat(3, minmax(0, 1fr));
}

.field-row.four {
  grid-template-columns: repeat(4, minmax(0, 1fr));
}

@media (max-width: 760px) {
  .field-row,
  .field-row.three,
  .field-row.four {
    grid-template-columns: minmax(0, 1fr);
  }
}

.switch-row {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 10px;
}

.switch-row .field-label {
  margin-right: 2px;
}

.token-row {
  display: flex;
  align-items: center;
  gap: 8px;
}

.proxy-input {
  display: flex;
  align-items: center;
  gap: 8px;
}

.proxy-select {
  width: 130px;
  flex: none;
}

.path-value {
  font-size: 12.5px;
  color: var(--text-3);
  word-break: break-all;
}

.save-bar {
  display: flex;
  justify-content: flex-end;
  padding: 2px 0 8px;
}
</style>
