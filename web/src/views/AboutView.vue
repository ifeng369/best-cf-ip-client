<script setup lang="ts">
import { ref } from 'vue';
import { MessagePlugin } from 'tdesign-vue-next';
import {
  InternetIcon,
  LogoGithubIcon,
  CloudDownloadIcon,
  SettingIcon,
  InfoCircleIcon,
  MailIcon
} from 'tdesign-icons-vue-next';
import { api } from '@/api/bridge';
import {
  checkAppUpdate,
  downloadAppUpdate,
  installAppUpdate,
  state
} from '@/stores/app';
import { errorMessage } from '@/utils/format';

const links = [
  {
    label: '项目主页',
    desc: 'ifeng369/best-cf-ip-client · GitHub',
    icon: LogoGithubIcon,
    url: 'https://github.com/ifeng369/best-cf-ip-client'
  },
  {
    label: 'Cloudflare IP 列表',
    desc: 'Cloudflare 官方 IP 段说明',
    icon: InfoCircleIcon,
    url: 'https://www.cloudflare.com/ips/'
  },
  {
    label: '问题反馈',
    desc: '提交 issue 或建议',
    icon: MailIcon,
    url: 'https://github.com/ifeng369/best-cf-ip-client/issues'
  }
];

const features = [
  {
    icon: CloudDownloadIcon,
    title: '每小时优选',
    desc: '自动获取上游源 IP，TCP/TLS/TTFB 两轮探测并按测速排序，定时上传结果。'
  },
  {
    icon: InternetIcon,
    title: 'GitHub 发布',
    desc: '通过 Contents API 更新仓库中的 best-cf-ip.txt，内容无变化时不产生提交。'
  },
  {
    icon: SettingIcon,
    title: '轻量可靠',
    desc: 'ASP.NET Core (.NET 10) 无头服务 + Vue 3 + TDesign，全部运行在飞牛 NAS。'
  }
];

function open(url: string) {
  window.open(url, '_blank', 'noopener');
}

function checkUpdate() {
  void checkAppUpdate(true);
}

function downloadUpdate() {
  void downloadAppUpdate();
}

function installUpdate() {
  void installAppUpdate();
}

const updateLogVisible = ref(false);
const updateLogPath = ref('');
const updateLogContent = ref('');

async function showUpdateLog() {
  try {
    const result = await api.appUpdateLog();
    updateLogPath.value = result.path;
    updateLogContent.value = result.content || '暂无更新日志';
    updateLogVisible.value = true;
  } catch (error) {
    MessagePlugin.error({ content: `读取更新日志失败：${errorMessage(error)}`, duration: 6000 });
  }
}
</script>

<template>
  <section class="about-view">
    <div class="about-hero card">
      <div class="about-logo">CF</div>
      <div class="about-title">CF 优选 IP</div>
      <div class="about-version">v{{ state.info?.version ?? '1.0.0' }} · 飞牛 fnOS</div>
      <div class="about-actions">
        <t-button
          class="update-button"
          variant="outline"
          size="small"
          :loading="state.appUpdateChecking"
          @click="checkUpdate"
        >
          检查更新
        </t-button>
        <t-button
          class="update-log-button"
          variant="text"
          theme="primary"
          size="small"
          @click="showUpdateLog"
        >
          更新日志
        </t-button>
      </div>
      <p class="about-desc">
        为飞牛 NAS 提供的 Cloudflare 优选 IP 客户端，定时从上游源拉取候选 IP，完成延迟与测速筛选后自动发布到 GitHub。
      </p>
      <div class="about-tags">
        <span>Vue 3</span>
        <span>TDesign</span>
        <span>.NET 10</span>
        <span>fnOS</span>
      </div>
    </div>

    <div v-if="state.appUpdate?.hasUpdate && state.appUpdate.release" class="update-card card">
      <div class="update-main">
        <div class="update-badge">NEW</div>
        <div class="update-text">
          <div class="update-title">发现新版本 v{{ state.appUpdate.release.version }}</div>
          <div class="update-notes">
            {{ state.appUpdate.release.notes || '包含功能优化和问题修复，建议更新。' }}
          </div>
        </div>
      </div>
      <div class="update-actions">
        <t-progress
          v-if="state.appUpdateProgress && state.appUpdateProgress.phase === 'downloading'"
          class="update-progress"
          theme="line"
          :percentage="state.appUpdateProgress.percent"
        />
        <t-button
          v-if="!state.appUpdatePath"
          theme="primary"
          size="small"
          :loading="state.appUpdateProgress?.phase === 'downloading'"
          @click="downloadUpdate"
        >
          下载更新
        </t-button>
        <t-button v-else theme="primary" size="small" @click="installUpdate">
          重启并安装
        </t-button>
      </div>
    </div>

    <div class="feature-grid">
      <div v-for="feature in features" :key="feature.title" class="feature-card card">
        <div class="feature-icon">
          <component :is="feature.icon" />
        </div>
        <div class="feature-title">{{ feature.title }}</div>
        <div class="feature-desc">{{ feature.desc }}</div>
      </div>
    </div>

    <div class="card links-card">
      <div class="links-title">相关链接</div>
      <div class="link-list">
        <button v-for="link in links" :key="link.label" class="link-item" type="button" @click="open(link.url)">
          <span class="link-icon"><component :is="link.icon" /></span>
          <span class="link-text">
            <span class="link-label">{{ link.label }}</span>
            <span class="link-desc">{{ link.desc }}</span>
          </span>
          <span class="link-arrow">→</span>
        </button>
      </div>
    </div>

    <div class="about-foot">
      Cloudflare 是 Cloudflare, Inc. 的商标，本项目与 Cloudflare 无关联
    </div>

    <t-dialog
      v-model:visible="updateLogVisible"
      header="更新日志"
      width="780px"
      placement="center"
      :footer="false"
    >
      <div class="update-log-wrap">
        <div class="update-log-path">{{ updateLogPath }}</div>
        <pre class="update-log">{{ updateLogContent }}</pre>
        <div class="update-log-actions">
          <t-button variant="outline" size="small" @click="updateLogVisible = false">关闭</t-button>
        </div>
      </div>
    </t-dialog>
  </section>
</template>

<style scoped>
.about-view {
  display: flex;
  flex-direction: column;
  gap: 14px;
  padding-bottom: 6px;
}

.about-hero {
  display: flex;
  flex-direction: column;
  align-items: center;
  padding: 30px 24px 24px;
  text-align: center;
  background: linear-gradient(180deg, #f8faff 0%, #ffffff 70%);
}

.about-logo {
  width: 76px;
  height: 76px;
  display: grid;
  place-items: center;
  border-radius: 50%;
  background: linear-gradient(135deg, #f6821f 0%, #fbad41 100%);
  color: #fff;
  font-size: 26px;
  font-weight: 700;
  letter-spacing: 1px;
  box-shadow: 0 10px 24px rgba(246, 130, 31, 0.25);
}

.about-actions {
  display: flex;
  align-items: center;
  gap: 6px;
  margin-top: 12px;
}

.update-card {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 16px;
  padding: 16px 20px;
  border-color: #cfe0ff;
  background: linear-gradient(180deg, #f5f9ff 0%, #ffffff 100%);
}

.update-main {
  min-width: 0;
  display: flex;
  align-items: flex-start;
  gap: 12px;
}

.update-badge {
  flex: none;
  margin-top: 1px;
  padding: 2px 8px;
  border-radius: 20px;
  background: var(--brand);
  color: #fff;
  font-size: 10.5px;
  font-weight: 700;
  letter-spacing: 0.4px;
}

.update-title {
  color: var(--text-1);
  font-size: 13.5px;
  font-weight: 600;
}

.update-notes {
  margin-top: 5px;
  max-height: 72px;
  overflow: auto;
  color: var(--text-2);
  font-size: 12px;
  line-height: 1.7;
  white-space: pre-wrap;
}

.update-actions {
  flex: none;
  display: flex;
  align-items: center;
  gap: 12px;
}

.update-progress {
  width: 130px;
}

.about-title {
  margin-top: 14px;
  font-size: 22px;
  font-weight: 700;
  color: var(--text-1);
}

.about-version {
  margin-top: 5px;
  color: var(--text-3);
  font-size: 12px;
}

.about-desc {
  max-width: 520px;
  margin: 14px 0 0;
  color: var(--text-2);
  font-size: 13px;
  line-height: 1.8;
}

.about-tags {
  display: flex;
  flex-wrap: wrap;
  justify-content: center;
  gap: 7px;
  margin-top: 16px;
}

.about-tags span {
  padding: 3px 10px;
  border-radius: 20px;
  background: var(--brand-soft);
  color: var(--brand);
  font-size: 11.5px;
}

.feature-grid {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: 14px;
}

.feature-card {
  padding: 18px;
}

.feature-icon {
  width: 38px;
  height: 38px;
  display: grid;
  place-items: center;
  border-radius: 11px;
  background: var(--brand-soft);
  color: var(--brand);
  font-size: 19px;
  margin-bottom: 11px;
}

.feature-title {
  font-size: 13.5px;
  font-weight: 600;
  color: var(--text-1);
}

.feature-desc {
  margin-top: 6px;
  color: var(--text-3);
  font-size: 11.5px;
  line-height: 1.7;
}

.links-card {
  padding: 17px 20px;
}

.links-title {
  margin-bottom: 8px;
  font-size: 15px;
  font-weight: 600;
}

.link-list {
  display: flex;
  flex-direction: column;
}

.link-item {
  display: flex;
  align-items: center;
  gap: 12px;
  padding: 11px 8px;
  border: none;
  border-bottom: 1px solid #f2f4f8;
  border-radius: 8px;
  background: transparent;
  text-align: left;
  cursor: pointer;
  transition: background 0.15s;
}

.link-item:last-child {
  border-bottom: none;
}

.link-item:hover {
  background: #f7f9fd;
}

.link-icon {
  width: 32px;
  height: 32px;
  display: grid;
  place-items: center;
  border-radius: 9px;
  background: var(--brand-soft);
  color: var(--brand);
  font-size: 16px;
}

.link-text {
  flex: 1;
  min-width: 0;
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.link-label {
  font-size: 13px;
  font-weight: 600;
  color: var(--text-1);
}

.link-desc {
  font-size: 11.5px;
  color: var(--text-3);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.link-arrow {
  color: var(--text-3);
  font-size: 14px;
}

.about-foot {
  text-align: center;
  color: var(--text-3);
  font-size: 11.5px;
  padding: 2px 0 10px;
}

.update-log-wrap {
  width: 100%;
  max-width: 860px;
  overflow: hidden;
}

.update-log-path {
  margin-bottom: 8px;
  color: #5b6473;
  font-size: 12px;
  word-break: break-all;
}

.update-log {
  max-height: 55vh;
  max-width: 100%;
  box-sizing: border-box;
  overflow: auto;
  margin: 0;
  padding: 12px;
  border-radius: 8px;
  background: #0f172a;
  color: #dbe4ff;
  font-size: 12px;
  line-height: 1.65;
  white-space: pre-wrap;
  overflow-wrap: anywhere;
  word-break: break-word;
  tab-size: 4;
}

.update-log-actions {
  display: flex;
  justify-content: flex-end;
  margin-top: 12px;
}
</style>
