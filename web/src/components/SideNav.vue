<script setup lang="ts">
import { InternetIcon, InfoCircleIcon, SettingIcon, TagIcon } from 'tdesign-icons-vue-next';
import { navigate, state } from '@/stores/app';
import type { PageKey } from '@/types';

const items: Array<{ key: PageKey; label: string; icon: any }> = [
  { key: 'ips', label: '优选 IP', icon: InternetIcon },
  { key: 'settings', label: '系统设置', icon: SettingIcon },
  { key: 'about', label: '关于应用', icon: InfoCircleIcon }
];
</script>

<template>
  <aside class="sidebar">
    <nav class="nav">
      <button
        v-for="item in items"
        :key="item.key"
        type="button"
        class="nav-item"
        :class="{ active: state.page === item.key }"
        @click="navigate(item.key)"
      >
        <component :is="item.icon" class="nav-icon" />
        <span>{{ item.label }}</span>
        <span v-if="item.key === 'about' && state.appUpdate?.hasUpdate" class="nav-dot"></span>
      </button>
    </nav>

    <div class="sidebar-bottom">
      <span class="version">
        <TagIcon />
        {{ state.info?.version ?? '1.0.0' }}
      </span>
    </div>
  </aside>
</template>

<style scoped>
.sidebar {
  width: 170px;
  flex: none;
  display: flex;
  flex-direction: column;
  background: #fff;
  border-right: 1px solid #eef0f4;
}

.nav {
  display: flex;
  flex-direction: column;
  gap: 6px;
  padding: 16px 12px 4px;
}

.nav-item {
  position: relative;
  display: flex;
  align-items: center;
  gap: 10px;
  height: 44px;
  padding: 0 14px;
  border: none;
  border-radius: 9px;
  background: transparent;
  color: #57606f;
  font-size: 14px;
  text-align: left;
  cursor: pointer;
  transition: background 0.16s, color 0.16s, box-shadow 0.16s;
}

.nav-icon {
  font-size: 18px;
  color: var(--brand);
  transition: color 0.16s;
}

.nav-item:hover {
  background: #f4f6fb;
  color: var(--brand-strong);
}

.nav-item.active {
  color: #fff;
  background: linear-gradient(90deg, #2f54eb 0%, #4169ff 100%);
  box-shadow: 0 7px 16px rgba(47, 84, 235, 0.26);
}

.nav-item.active .nav-icon {
  color: #fff;
}

.nav-dot {
  width: 7px;
  height: 7px;
  margin-left: auto;
  border-radius: 50%;
  background: #ff7d00;
  box-shadow: 0 0 0 2px #fff;
}

.sidebar-bottom {
  margin-top: auto;
  padding: 18px 24px 22px;
}

.version {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  color: #9aa3b2;
  font-size: 12.5px;
}

.version :deep(.t-icon) {
  color: #7d9bff;
  font-size: 14px;
}
</style>
